using System.ComponentModel.DataAnnotations;

namespace SmartMetro.API.Models
{
    public class Station
    {
        [Key]
        public int StationId { get; set; }
        [Required]
        public string StationName { get; set; } = string.Empty;
        public int LineNumber { get; set; } = 1;
        public int InterchangeLine { get; set; } = 0;
        public bool IsActive { get; set; } = true;
    }
}