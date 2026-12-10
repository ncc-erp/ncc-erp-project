using System.Collections.Generic;

namespace ProjectManagement.APIs.TimesheetProjects.Dto
{
    public sealed class AcceptanceReportDto
    {
        public string Role { get; set; }

        public List<string> Descriptions { get; set; } = new List<string>();

        public List<string> VietnameseDescriptions { get; set; } = new List<string>();
    }

    public sealed class AcceptanceReportResponseDto
    {
        public List<AcceptanceReportDto> Items { get; set; } = new List<AcceptanceReportDto>();
    }

    public sealed class AcceptanceReportRequest
    {
        public long UserId { get; set; }

        public long TimesheetProjectId { get; set; }

        public string Language { get; set; } = "vn";
    }

    public sealed class AcceptanceReportStatusDto
    {
        public string ExportId { get; set; }
        public string Status { get; set; }
        public string FileName { get; set; }
        public string DownloadUrl { get; set; }
        public string Stage { get; set; }
        public string ErrorMessage { get; set; }
    }

    public sealed class AcceptanceReportSource
    {
        public int? TenantId { get; set; }
        public string FilePath { get; set; }
        public string ProjectName { get; set; }
        public int Year { get; set; }
        public int Month { get; set; }
    }

}
