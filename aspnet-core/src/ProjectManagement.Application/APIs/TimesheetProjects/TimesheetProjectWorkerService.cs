using Abp;
using Abp.Auditing;
using Abp.Domain.Uow;
using Abp.Application.Services;
using Abp.Dependency;
using Abp.Domain.Repositories;
using Abp.UI;
using Hangfire;
using Hangfire.Server;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using ProjectManagement.APIs.TimesheetProjects.Dto;
using ProjectManagement.Authorization.Users;
using ProjectManagement.Entities;
using ProjectManagement.Helper;
using ProjectManagement.Net.MimeTypes;
using ProjectManagement.Services.AI;
using ProjectManagement.Services.Komu;
using ProjectManagement.UploadFilesService;
using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace ProjectManagement.APIs.TimesheetProjects
{
    [RemoteService(false)]
    public class TimesheetProjectWorkerService : ApplicationService, ITransientDependency
    {
        internal const string ReadyParameter = "AcceptanceReportReady";
        internal const string DownloadParameter = "AcceptanceReportDownloadUrl";
        internal const string ReportFileNameParameter = "AcceptanceReportFileName";
        internal const string StageParameter = "AcceptanceReportStage";
        internal const string ErrorParameter = "AcceptanceReportError";
        internal const string AiStartedParameter = "AcceptanceReportAiStartedAtUtc";

        private readonly IWebHostEnvironment _hostingEnvironment;
        private readonly UploadFileService _uploadFileService;
        private readonly IRepository<TimesheetProject, long> _reportProjects;
        private readonly IRepository<User, long> _reportUsers;
        private readonly KomuService _komuService;
        private readonly IAiService _ai;
        private readonly ExportAcceptanceReportHelper _helper;
        private readonly ILogger<TimesheetProjectWorkerService> _logger;
        private readonly IConfiguration _configuration;

        public TimesheetProjectWorkerService(
            IWebHostEnvironment hostingEnvironment,
            UploadFileService uploadFileService,
            IRepository<TimesheetProject, long> reportProjects,
            IRepository<User, long> reportUsers,
            KomuService komuService,
            IAiService ai,
            ExportAcceptanceReportHelper helper,
            ILogger<TimesheetProjectWorkerService> logger,
            IConfiguration configuration)
        {
            _hostingEnvironment = hostingEnvironment;
            _uploadFileService = uploadFileService;
            _reportProjects = reportProjects;
            _reportUsers = reportUsers;
            _komuService = komuService;
            _ai = ai;
            _helper = helper;
            _logger = logger;
            _configuration = configuration;
        }

        internal async Task<AcceptanceReportSource> FindReportSourceAsync(long timesheetProjectId, long userId)
        {
            using var unit = UnitOfWorkManager.Begin(new UnitOfWorkOptions { IsTransactional = false });
            var users = _reportUsers.GetAll().IgnoreQueryFilters()
                .Where(user => user.Id == userId && !user.IsDeleted);
            var source = await _reportProjects.GetAll().IgnoreQueryFilters()
                .Where(project => project.Id == timesheetProjectId && !project.IsDeleted &&
                    !project.Project.IsDeleted && !project.Timesheet.IsDeleted &&
                    users.Any(user => user.TenantId == project.TenantId))
                .Select(project => new AcceptanceReportSource
                {
                    TenantId = project.TenantId,
                    FilePath = project.FilePath,
                    ProjectName = project.Project.Name,
                    Year = project.Timesheet.Year,
                    Month = project.Timesheet.Month
                })
                .FirstOrDefaultAsync();
            await unit.CompleteAsync();
            return source;
        }

        [DisableAuditing]
        [UnitOfWork(IsDisabled = true)]
        [AutomaticRetry(Attempts = 2, DelaysInSeconds = new[] { 2, 5 })]
        public virtual async Task RunAcceptanceReportAsync(AcceptanceReportWork work, PerformContext context, CancellationToken cancellationToken)
        {
            work.ExportId = context.BackgroundJob.Id;
            if (context.GetJobParameter<bool>(ReadyParameter))
                return;

            var elapsed = Stopwatch.StartNew();
            context.SetJobParameter(ErrorParameter, null);
            try
            {
                work.DownloadUrl = context.GetJobParameter<string>(DownloadParameter);
                if (work.DownloadUrl == null)
                {
                    context.SetJobParameter(StageParameter, "Reading timesheet");
                    _logger.LogInformation("Acceptance Report {ExportId} reading source", work.ExportId);
                    var source = await FindReportSourceAsync(work.TimesheetProjectId, work.UserId);
                    if (source == null)
                        throw new UserFriendlyException("The timesheet project is no longer accessible.");

                    var language = work.Language;
                    if (string.IsNullOrWhiteSpace(source.FilePath))
                        throw new UserFriendlyException("The project does not have a timesheet file.");

                    var instructions = ExportAcceptanceReportHelper.GetInstructions(language);
                    var webRoot = string.IsNullOrWhiteSpace(_hostingEnvironment.WebRootPath)
                        ? Path.Combine(_hostingEnvironment.ContentRootPath, "wwwroot")
                        : _hostingEnvironment.WebRootPath;
                    var templatePath = Path.Combine(webRoot, "template", ExportAcceptanceReportHelper.GetTemplateFileName(language));
                    if (!File.Exists(templatePath))
                        throw new UserFriendlyException("Acceptance Report template was not found.");

                    context.SetJobParameter(StageParameter, "Downloading timesheet");
                    var sourceBytes = await _uploadFileService.DownloadTimesheetFileAsync(source.FilePath);
                    context.SetJobParameter(StageParameter, "Reading timesheet");
                    var input = _helper.ReadTimesheetFile(sourceBytes, source.FilePath);
                    context.SetJobParameter(StageParameter, "Generating report with AI");
                    var reply = await GenerateReportReplyAsync(work, context, instructions, input, cancellationToken);
                    _logger.LogInformation("Acceptance Report {ExportId} received AI content ({Characters} characters)",
                        work.ExportId, reply?.Length ?? 0);

                    const string invalidReport = "AI couldn't generate a valid acceptance report. Please try again.";
                    AcceptanceReportResponseDto response;
                    try
                    {
                        response = string.IsNullOrWhiteSpace(reply) ? null : System.Text.Json.JsonSerializer.Deserialize<AcceptanceReportResponseDto>(
                            reply, new System.Text.Json.JsonSerializerOptions { PropertyNameCaseInsensitive = true });
                    }
                    catch (System.Text.Json.JsonException)
                    {
                        throw new UserFriendlyException(invalidReport);
                    }

                    if (response?.Items == null || !_helper.ValidateAiResponse(response.Items, language).IsValid)
                        throw new UserFriendlyException(invalidReport);

                    context.SetJobParameter(StageParameter, "Building document");
                    var template = await File.ReadAllBytesAsync(templatePath, cancellationToken);
                    var report = _helper.BuildAcceptanceReport(template, response.Items, language);
                    var project = new string((source.ProjectName ?? "Project").Take(80)
                        .Select(c => char.IsLetterOrDigit(c) || c == '-' || c == '_' ? c : '_').ToArray());
                    if (string.IsNullOrWhiteSpace(project))
                        project = "Project";
                    work.FileName = $"BBNT_{project}_{source.Year}_{source.Month:00}{(language == "en" ? "_en" : string.Empty)}.docx";
                    context.SetJobParameter(StageParameter, "Uploading report");
                    _logger.LogInformation("Acceptance Report {ExportId} uploading DOCX ({Bytes} bytes)", work.ExportId, report.Length);
                    await UploadAcceptanceReportAsync(work, report);
                    context.SetJobParameter(ReportFileNameParameter, work.FileName);
                    context.SetJobParameter(DownloadParameter, work.DownloadUrl);
                }
                context.SetJobParameter(StageParameter, "Ready");
                context.SetJobParameter(ReadyParameter, true);

                await NotifyReportKomuAsync(work);
                _logger.LogInformation("Acceptance Report {ExportId} completed", work.ExportId);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception error)
            {
                _logger.LogError(error, "Acceptance Report {ExportId} failed at {Stage} after {ElapsedMs}ms",
                    work.ExportId, context.GetJobParameter<string>(StageParameter), elapsed.ElapsedMilliseconds);
                context.SetJobParameter(ErrorParameter, error is UserFriendlyException ? error.Message :
                    "Could not create the acceptance report. Please try again.");
                throw;
            }
        }

        private async Task<string> GenerateReportReplyAsync(AcceptanceReportWork work, PerformContext context,
            string instructions, string input, CancellationToken cancellationToken)
        {
            var startedAt = context.GetJobParameter<DateTime?>(AiStartedParameter) ?? DateTime.UtcNow;
            context.SetJobParameter(AiStartedParameter, startedAt);
            var remaining = startedAt.AddMinutes(10) - DateTime.UtcNow;
            const string timeoutMessage = "AI generation exceeded 10 minutes. Please export the report again.";
            if (remaining <= TimeSpan.Zero)
                throw new UserFriendlyException(timeoutMessage);

            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(remaining);
            _logger.LogInformation("Acceptance Report {ExportId} starting AI with {RemainingSeconds}s remaining",
                work.ExportId, (int)remaining.TotalSeconds);
            try
            {
                return await _ai.GenerateAsync(instructions, $"DATA_BEGIN{input}DATA_END", timeout.Token);
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested && timeout.IsCancellationRequested)
            {
                throw new UserFriendlyException(timeoutMessage);
            }
        }

        private async Task UploadAcceptanceReportAsync(AcceptanceReportWork work, byte[] report)
        {
            using var stream = new MemoryStream(report);
            var file = new FormFile(stream, 0, report.Length, "file", work.FileName)
            {
                Headers = new HeaderDictionary(),
                ContentType = MimeTypeNames.ApplicationVndOpenxmlformatsOfficedocumentWordprocessingmlDocument
            };
            var key = await _uploadFileService.UploadAcceptanceReportFileAsync(file, work.ExportId, work.FileName);
            var serverRoot = _configuration["App:ServerRootAddress"].TrimEnd('/');
            work.DownloadUrl = $"{serverRoot}/api/services/app/TimesheetProject/DownloadAcceptanceReportFile?filePath={Uri.EscapeDataString(key)}";
            _logger.LogInformation("Acceptance Report {ExportId} uploaded", work.ExportId);
        }

        private async Task NotifyReportKomuAsync(AcceptanceReportWork work)
        {
            try
            {
                if (work.DownloadUrl == null)
                    return;

                string mezonUserId;
                using (var unit = UnitOfWorkManager.Begin(new UnitOfWorkOptions { IsTransactional = false }))
                {
                    mezonUserId = await _reportUsers.GetAll().IgnoreQueryFilters()
                        .Where(user => user.Id == work.UserId && !user.IsDeleted)
                        .Select(user => user.MezonUserId).FirstOrDefaultAsync();
                    await unit.CompleteAsync();
                }

                if (string.IsNullOrWhiteSpace(mezonUserId))
                {
                    _logger.LogWarning("Komu notification for Acceptance Report {ExportId} skipped because the requester has no Mezon user ID", work.ExportId);
                    return;
                }

                _komuService.NotifyToMezonUserId(mezonUserId,
                    $"Your acceptance report is ready! You can download it here:\n{work.DownloadUrl}");
            }
            catch (Exception error)
            {
                _logger.LogWarning("Acceptance Report {ExportId} could not dispatch the Komu notification ({ErrorType})",
                    work.ExportId, error.GetType().Name);
            }
        }
    }

}
