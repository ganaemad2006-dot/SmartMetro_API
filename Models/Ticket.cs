using System.ComponentModel.DataAnnotations;

namespace SmartMetro.API.Models
{
    public class Ticket
    {
        [Key]
        public int TicketId { get; set; }
        public int TripId { get; set; }
        public string TicketType { get; set; } = "Digital";
        public string QrCode { get; set; } = Guid.NewGuid().ToString();
        public bool IsValid { get; set; } = true;
    }
}