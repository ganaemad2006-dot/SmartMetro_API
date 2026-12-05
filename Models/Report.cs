using System.ComponentModel.DataAnnotations;

namespace SmartMetro.API.Models
{
    public class Report
    {
        [Key]
        public int ReportId { get; set; }
        public int AdminId { get; set; }
        public string ReportType { get; set; } = string.Empty;
        public DateTime GeneratedDate { get; set; } = DateTime.UtcNow;
        public string Content { get; set; } = string.Empty;
    }
}