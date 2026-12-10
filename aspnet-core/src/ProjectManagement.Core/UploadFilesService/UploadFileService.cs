
using Abp.Application.Services;
using Abp.Dependency;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using ProjectManagement.MultiTenancy;
using System;
using System.Threading.Tasks;

namespace ProjectManagement.UploadFilesService
{
    public class UploadFileService: ApplicationService, ITransientDependency
    {
       
        private readonly ILogger<UploadFileService> _logger;
        private readonly IUploadFileService _fileService;
        private readonly TenantManager _tenantManager;
        public UploadFileService(
            IUploadFileService fileService, 
            ILogger<UploadFileService> logger,
            TenantManager tenantManager)
        {
            _fileService = fileService;
            _logger = logger;
            _tenantManager = tenantManager;
        }

        public Task<string> UploadFileAsync(IFormFile file, string[] allowFileTypes, string filePath)
        {
            throw new NotImplementedException();
        }

        public async Task<string> UploadCvAsync(IFormFile file, string fileName)
        {
            var tenantName = getSessionTenantName();
            var filePath = await _fileService.UploadCvFileAsync(file, tenantName, fileName);
            return filePath;
        }

        public async Task<string> UploadAvatarAsync(IFormFile file)
        {
            var tenantName = getSessionTenantName();
            var filePath = await _fileService.UploadAvatarAsync(file,tenantName);
            return filePath;
        }
        public async Task<string> UploadTimesheetFileAsync(IFormFile file, int year, int month, string filename)
        {
            var tenantName = getSessionTenantName();        
            var filePath = await _fileService.UploadTimsheetAsync(file, tenantName, year, month, filename);
            return filePath;
        }

        public async Task<byte[]> DownloadTimesheetFileAsync(string filePath)
        {
            return await _fileService.DownloadFileAsync(filePath);
        }

        public async Task<byte[]> DownloadCvLinkAsync(string filePath)
        {
            return await _fileService.DownloadFileAsync(filePath);
        }

        private string getSessionTenantName()
        {
            if (!AbpSession.TenantId.HasValue)
            {
                return "host";
            }

            var tenant = _tenantManager.GetById(AbpSession.TenantId.Value);
            
            return tenant.TenancyName.ToLower();
        }

        public async Task<string> UploadPunishmentFileAsync(IFormFile file, string filename)
        {
            var tenantName = getSessionTenantName();
            var filePath = await _fileService.UploadPunishmentFileAsync(file, tenantName, filename);
            return filePath;
        }

        public async Task<byte[]> DownloadPunishmentFileAsync(string filePath)
        {
            return await _fileService.DownloadFileAsync(filePath);
        }

        public async Task<string> UploadAcceptanceReportFileAsync(IFormFile file, string exportId, string fileName)
        {
            return await _fileService.UploadAcceptanceReportFileAsync(file, exportId, fileName);
        }

        public Task<byte[]> DownloadAcceptanceReportFileAsync(string filePath)
        {
            return _fileService.DownloadFileAsync(filePath);
        }
    }
}
