using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace SmartMetro.API.Models
{
    public class Subscription
    {
        [Key]
        public int SubscriptionId { get; set; }
        public int UserId { get; set; }
        public string PlanName { get; set; } = string.Empty; 
        public int RemainingTrips { get; set; }
        [Column(TypeName = "decimal(18,2)")]
        public decimal PricePaid { get; set; }
        public DateTime ExpiryDate { get; set; }
    }
}