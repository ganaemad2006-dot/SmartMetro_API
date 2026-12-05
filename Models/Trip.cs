using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace SmartMetro.API.Models
{
    public class Trip
    {
        [Key]
        public int TripId { get; set; }
        public int UserId { get; set; }
        public int StartStationId { get; set; }
        public int EndStationId { get; set; }
        public DateTime TripDate { get; set; } = DateTime.UtcNow;
        [Column(TypeName = "decimal(18,2)")]
        public decimal FareAmount { get; set; }
        public string TicketCode { get; set; } = string.Empty;
        public string TripType { get; set; } = "OneWay";
        public int RemainingUses { get; set; } = 1;
    }
}