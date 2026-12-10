namespace ProjectManagement.APIs.TimesheetProjects
{
    public sealed class AcceptanceReportWork
    {
        public AcceptanceReportWork(long userId, long timesheetProjectId, string language)
        {
            UserId = userId;
            TimesheetProjectId = timesheetProjectId;
            Language = language;
        }

        public long UserId { get; }
        public long TimesheetProjectId { get; }
        public string Language { get; }
        internal string ExportId { get; set; }
        internal string DownloadUrl { get; set; }
        internal string FileName { get; set; }
    }
}
