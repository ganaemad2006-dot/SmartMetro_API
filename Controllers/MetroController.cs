using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SmartMetro.API.Data;
using SmartMetro.API.Models;
using System.Text.RegularExpressions;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace SmartMetro.API.Controllers
{
    [Route("api/[controller]")]
    [ApiController]
    public class MetroController : ControllerBase
    {
        private readonly AppDbContext _context;

        private readonly AdminDbContext _admin;

        private readonly ExtrasDbContext _extras;

        public MetroController(AppDbContext context, AdminDbContext admin, ExtrasDbContext extras)
        {
            _extras = extras;
            _context = context;
            _admin = admin;
        }

        private int CurrentUserId => int.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);

        private async Task SignInUser(User user)
        {
            var identity = new ClaimsIdentity(new[]
            {
                new Claim(ClaimTypes.NameIdentifier, user.UserId.ToString()),
                new Claim(ClaimTypes.Name, user.Name),
                new Claim(ClaimTypes.Role, user.Role)
            }, CookieAuthenticationDefaults.AuthenticationScheme);

            await HttpContext.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme, new ClaimsPrincipal(identity));
        }

        private async Task<UserAccess> GetAccess(int userId) =>
            await _admin.UserAccess.FindAsync(userId) ?? new UserAccess { UserId = userId };

        private async Task<bool> Allowed(Func<UserAccess, bool> permission)
        {
            if (User.IsInRole("Admin")) return true;
            return User.IsInRole("Staff") && permission(await GetAccess(CurrentUserId));
        }

        private IActionResult NoPermission() =>
            StatusCode(403, new { valid = false, message = "You do not have permission for this action." });

        private async Task<List<int>> ClosedLines() =>
            await _admin.MetroLines.Where(l => !l.IsActive).Select(l => l.LineNumber).ToListAsync();

        private const int HashIterations = 100_000;

        public static string HashPassword(string password)
        {
            var salt = RandomNumberGenerator.GetBytes(16);
            var hash = Rfc2898DeriveBytes.Pbkdf2(password, salt, HashIterations, HashAlgorithmName.SHA256, 32);
            return $"PBKDF2.{HashIterations}.{Convert.ToBase64String(salt)}.{Convert.ToBase64String(hash)}";
        }

        private static bool IsOldHash(string stored) => !stored.StartsWith("PBKDF2.");

        public static bool VerifyPassword(string password, string stored)
        {
            if (IsOldHash(stored))
                return stored == Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(password)));

            var p = stored.Split('.');
            var expected = Convert.FromBase64String(p[3]);
            var actual = Rfc2898DeriveBytes.Pbkdf2(password, Convert.FromBase64String(p[2]), int.Parse(p[1]), HashAlgorithmName.SHA256, expected.Length);
            return CryptographicOperations.FixedTimeEquals(actual, expected);
        }

        private async Task SaveQuestion(int userId, RegisterDto dto)
        {
            if (string.IsNullOrWhiteSpace(dto.SecurityQuestion) || string.IsNullOrWhiteSpace(dto.SecurityAnswer)) return;
            var s = await _extras.SecurityFor(userId);
            s.Question = dto.SecurityQuestion.Trim();
            s.AnswerHash = HashPassword(FeaturesController.NormalizeAnswer(dto.SecurityAnswer));
            await _extras.SaveChangesAsync();
        }

        [HttpPost("register")]
        public async Task<IActionResult> Register([FromBody] RegisterDto dto)
        {
            if (string.IsNullOrWhiteSpace(dto.FullName) || string.IsNullOrWhiteSpace(dto.Email) || string.IsNullOrWhiteSpace(dto.PasswordHash))
                return BadRequest(new { message = "All fields are required." });
            if (dto.PasswordHash.Length < 6)
                return BadRequest(new { message = "Password must be at least 6 characters." });
            if (string.IsNullOrWhiteSpace(dto.SecurityQuestion) || string.IsNullOrWhiteSpace(dto.SecurityAnswer))
                return BadRequest(new { message = "Choose a security question and answer it." });

            var cleanEmail = dto.Email.Trim().ToLower();
            if (await _context.Users.AnyAsync(u => u.Email.ToLower() == cleanEmail))
                return BadRequest(new { message = "Email already registered. Please sign in." });

            var user = new User
            {
                Name = dto.FullName.Trim(),
                Email = cleanEmail,
                PasswordHash = HashPassword(dto.PasswordHash),
                Role = "Passenger"
            };

            _context.Users.Add(user);
            await _context.SaveChangesAsync();

            var card = new SmartCard { UserId = user.UserId, Balance = 50.00m };
            _context.SmartCards.Add(card);
            await _context.SaveChangesAsync();
            await SaveQuestion(user.UserId, dto);
            await SignInUser(user);

            return Ok(new
            {
                userId = user.UserId,
                fullName = user.Name,
                role = user.Role,
                cardId = card.CardId,
                balance = card.Balance
            });
        }

        [HttpGet("setup-needed")]
        public async Task<IActionResult> SetupNeeded() =>
            Ok(new { needed = !await _context.Users.AnyAsync(u => u.Role == "Admin") });

        [HttpPost("setup-admin")]
        public async Task<IActionResult> SetupAdmin([FromBody] RegisterDto dto)
        {
            if (await _context.Users.AnyAsync(u => u.Role == "Admin"))
                return BadRequest(new { message = "An administrator already exists. Please sign in." });

            if (string.IsNullOrWhiteSpace(dto.FullName) || string.IsNullOrWhiteSpace(dto.Email) || string.IsNullOrWhiteSpace(dto.PasswordHash))
                return BadRequest(new { message = "All fields are required." });
            if (dto.PasswordHash.Length < 6)
                return BadRequest(new { message = "Password must be at least 6 characters." });

            var email = dto.Email.Trim().ToLower();
            if (await _context.Users.AnyAsync(u => u.Email.ToLower() == email))
                return BadRequest(new { message = "Email already registered. Use a different email." });

            var user = new User
            {
                Name = dto.FullName.Trim(),
                Email = email,
                PasswordHash = HashPassword(dto.PasswordHash),
                Role = "Admin"
            };
            _context.Users.Add(user);
            await _context.SaveChangesAsync();
            await SaveQuestion(user.UserId, dto);
            await SignInUser(user);

            return Ok(new { userId = user.UserId, fullName = user.Name, role = user.Role });
        }

        [HttpPost("login")]
        public async Task<IActionResult> Login([FromBody] LoginDto dto)
        {
            if (string.IsNullOrWhiteSpace(dto.Email) || string.IsNullOrWhiteSpace(dto.PasswordHash))
                return BadRequest(new { message = "Email and password are required." });

            var cleanEmail = dto.Email.Trim().ToLower();
            var user = await _context.Users.FirstOrDefaultAsync(u => u.Email.ToLower() == cleanEmail);

            if (user == null)
                return Unauthorized(new { message = "Invalid email or password." });

            var security = await _extras.SecurityFor(user.UserId);
            if (security.IsLocked)
                return Unauthorized(new { message = "Too many attempts. Try again after 15 minutes." });

            if (!VerifyPassword(dto.PasswordHash, user.PasswordHash))
            {
                security.Fail();
                await _extras.SaveChangesAsync();
                return Unauthorized(new { message = "Invalid email or password." });
            }

            security.Reset();
            await _extras.SaveChangesAsync();
            if (IsOldHash(user.PasswordHash))
            {
                user.PasswordHash = HashPassword(dto.PasswordHash);
                await _context.SaveChangesAsync();
            }

            var access = await GetAccess(user.UserId);
            if (access.IsDisabled)
                return Unauthorized(new { message = "This account is disabled. Contact the administrator." });

            await SignInUser(user);

            var card = await _context.SmartCards.FirstOrDefaultAsync(c => c.UserId == user.UserId);
            if (card == null)
            {
                card = new SmartCard { UserId = user.UserId, Balance = 50.00m };
                _context.SmartCards.Add(card);
                await _context.SaveChangesAsync();
            }

            var activeSub = await _context.Subscriptions
                .FirstOrDefaultAsync(s => s.UserId == user.UserId && s.ExpiryDate > DateTime.UtcNow && s.RemainingTrips > 0);

            return Ok(new
            {
                userId = user.UserId,
                fullName = user.Name,
                role = user.Role,
                cardId = card.CardId,
                balance = card.Balance,
                subscription = activeSub,
                permissions = new
                {
                    canValidateTickets = access.CanValidateTickets,
                    canViewTickets = access.CanViewTickets,
                    canViewStations = access.CanViewStations
                }
            });
        }

        [HttpPost("logout")]
        public async Task<IActionResult> Logout()
        {
            await HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
            return Ok(new { message = "Signed out." });
        }

        [HttpGet("stations")]
        public async Task<IActionResult> GetStations([FromQuery] bool includeInactive = false)
        {
            if (includeInactive && !await Allowed(a => a.CanViewStations))
                return NoPermission();

            var query = _context.Stations.AsQueryable();
            if (!includeInactive)
            {
                var closed = await ClosedLines();
                query = query.Where(s => s.IsActive && !closed.Contains(s.LineNumber));
            }

            var list = await query.OrderBy(s => s.LineNumber).ThenBy(s => s.StationId).ToListAsync();
            return Ok(list);
        }

        [HttpGet("lines")]
        public async Task<IActionResult> GetLines() =>
            Ok(await _admin.MetroLines.OrderBy(l => l.LineNumber).ToListAsync());


        [HttpGet("route-preview")]
        public async Task<IActionResult> RoutePreview([FromQuery] int startId, [FromQuery] int endId)
        {
            var all = await _context.Stations.ToListAsync();
            var start = all.FirstOrDefault(s => s.StationId == startId);
            var end = all.FirstOrDefault(s => s.StationId == endId);

            if (start == null || end == null || start.StationId == end.StationId)
                return BadRequest(new { message = "Select two different stations." });

            var routeInfo = CalculateRoute(all, start, end);
            return Ok(routeInfo);
        }

       
        private static int StopsBetween(List<Station> all, Station a, Station b)
        {
            var ids = all.Where(s => s.LineNumber == a.LineNumber).Select(s => s.StationId).OrderBy(id => id).ToList();
            return Math.Abs(ids.IndexOf(b.StationId) - ids.IndexOf(a.StationId));
        }

        private static object CalculateRoute(List<Station> all, Station start, Station end)
        {
            int stops;
            string transferNote;
            string transferStation = "Direct (No Transfer)";

            if (start.LineNumber == end.LineNumber)
            {
                stops = StopsBetween(all, start, end);
                transferNote = $"Direct trip on Line {start.LineNumber}.";
            }
            else
            {
                var hubOnStart = all.FirstOrDefault(s => s.LineNumber == start.LineNumber && s.InterchangeLine == end.LineNumber);
               var hubOnEnd = all.FirstOrDefault(s => s.LineNumber == end.LineNumber && s.InterchangeLine == start.LineNumber);

                if (hubOnStart != null && hubOnEnd != null)
                {
                    stops = StopsBetween(all, start, hubOnStart) + StopsBetween(all, hubOnEnd, end);
                    transferStation = hubOnStart.StationName.Replace(" (Line 2)", "").Replace(" (Line 3)", "");
                    transferNote = $"Take Line {start.LineNumber}, transfer at {transferStation} to Line {end.LineNumber}.";
                }
                else
                {
                    stops = Math.Abs(end.StationId - start.StationId);
                    transferStation = "Sadat / Attaba";
                    transferNote = $"Transfer between Line {start.LineNumber} and Line {end.LineNumber}.";
                }
            }

            if (stops == 0) stops = 1;
            decimal baseFare = stops <= 9 ? 10.00m : (stops <= 16 ? 15.00m : 20.00m);
            int estMinutes = stops * 2 + (start.LineNumber != end.LineNumber ? 5 : 0);

            return new
            {
                stops,
                baseFare,
                estMinutes,
                transferStation,
                transferNote
            };
        }

        [HttpPost("book-trip")]
        [Authorize(Roles = "Passenger")]
        public async Task<IActionResult> BookTrip([FromBody] BookTripDto dto)
        {
            var userId = CurrentUserId;
            var card = await _context.SmartCards.FirstOrDefaultAsync(c => c.UserId == userId);
            if (card == null) return NotFound(new { message = "User wallet not found." });

            var all = await _context.Stations.ToListAsync();
            var start = all.FirstOrDefault(s => s.StationId == dto.StartStationId);
            var end = all.FirstOrDefault(s => s.StationId == dto.EndStationId);

            if (start == null || end == null || !start.IsActive || !end.IsActive)
                return BadRequest(new { message = "Selected station is unavailable." });

            var closedLines = await ClosedLines();
            if (closedLines.Contains(start.LineNumber) || closedLines.Contains(end.LineNumber))
                return BadRequest(new { message = "This metro line is currently out of service." });

            if (start.StationId == end.StationId)
                return BadRequest(new { message = "Departure and destination cannot be the same." });

            dynamic info = CalculateRoute(all, start, end);
            decimal baseFare = info.baseFare;
            int stops = info.stops;
            string transferNote = info.transferNote;

            bool isRoundTrip = dto.TripType == "RoundTrip";
            decimal totalFare = isRoundTrip ? baseFare * 2 : baseFare;
            int usesNeeded = isRoundTrip ? 2 : 1;

            if (dto.PaymentMethod == "Subscription")
            {
                var sub = await _context.Subscriptions
                    .FirstOrDefaultAsync(s => s.UserId == userId && s.ExpiryDate > DateTime.UtcNow && s.RemainingTrips >= usesNeeded);

                if (sub == null)
                    return BadRequest(new { message = "No active subscription with enough trips." });

                sub.RemainingTrips -= usesNeeded;
                totalFare = 0;
            }
            else if (dto.PaymentMethod == "Visa")
            {
                if (string.IsNullOrWhiteSpace(dto.VisaNumber) || dto.VisaNumber.Replace(" ", "").Length < 12)
                    return BadRequest(new { message = "Enter a valid Visa card number." });
            }
            else
            {
                if (card.Balance < totalFare)
                    return BadRequest(new { message = $"Insufficient balance ({card.Balance} EGP). Required: {totalFare} EGP." });

                card.Balance -= totalFare;
            }

            string prefix = isRoundTrip ? "RT" : "OW";
            string code = $"MTR-{prefix}-{Guid.NewGuid().ToString("N")[..6].ToUpper()}";

            var trip = new Trip
            {
                UserId = userId,
                StartStationId = dto.StartStationId,
                EndStationId = dto.EndStationId,
                FareAmount = totalFare,
                TripDate = DateTime.UtcNow,
                TicketCode = code,
                TripType = isRoundTrip ? "Round-Trip" : "One-Way",
                RemainingUses = usesNeeded
            };

            _context.Trips.Add(trip);
            await _context.SaveChangesAsync();

            return Ok(new
            {
                from = start.StationName,
                to = end.StationName,
                tripType = trip.TripType,
                paymentMethod = dto.PaymentMethod,
                stops,
                transferNote,
                farePaid = totalFare,
                remainingBalance = card.Balance,
                ticketQr = code
            });
        }

        [HttpGet("my-tickets/{userId}")]
        [Authorize(Roles = "Passenger")]
        public async Task<IActionResult> GetMyTickets(int userId)
        {
            if (userId != CurrentUserId) return NoPermission();

            var stations = await _context.Stations.ToDictionaryAsync(s => s.StationId, s => s.StationName);
            var trips = await _context.Trips
                .Where(t => t.UserId == userId)
                .OrderByDescending(t => t.TripDate)
                .ToListAsync();

            var result = trips.Select(t => new
            {
                t.TripId,
                from = stations.GetValueOrDefault(t.StartStationId, "Unknown"),
                to = stations.GetValueOrDefault(t.EndStationId, "Unknown"),
                t.TripType,
                t.FareAmount,
                t.TicketCode,
                t.RemainingUses,
                status = t.RemainingUses > 0 ? "Active" : "Used",
                date = t.TripDate.ToLocalTime().ToString("yyyy-MM-dd HH:mm")
            });

            return Ok(result);
        }

        [HttpPost("subscriptions/buy")]
        [Authorize(Roles = "Passenger")]
        public async Task<IActionResult> BuySubscription([FromBody] BuySubDto dto)
        {
            var userId = CurrentUserId;
            var card = await _context.SmartCards.FirstOrDefaultAsync(c => c.UserId == userId);
            if (card == null) return NotFound(new { message = "Wallet not found." });

            decimal price;
            int trips;
            int days;

            switch (dto.PlanName)
            {
                case "Student":
                    price = 75m; trips = 60; days = 90;
                    break;
                case "Quarterly":
                    price = 280m; trips = 180; days = 90;
                    break;
                default: 
                    dto.PlanName = "Monthly";
                    price = 120m; trips = 60; days = 30;
                    break;
            }

            if (card.Balance < price)
                return BadRequest(new { message = $"Insufficient wallet balance. Need {price} EGP." });

            card.Balance -= price;

            var existing = await _context.Subscriptions
                .Where(s => s.UserId == userId && s.ExpiryDate > DateTime.UtcNow)
                .ToListAsync();
            foreach (var old in existing)
            {
                old.RemainingTrips = 0;
                old.ExpiryDate = DateTime.UtcNow;
            }

            var sub = new Subscription
            {
                UserId = userId,
                PlanName = dto.PlanName,
                RemainingTrips = trips,
                PricePaid = price,
                ExpiryDate = DateTime.UtcNow.AddDays(days)
            };

            _context.Subscriptions.Add(sub);
            await _context.SaveChangesAsync();

            return Ok(new { newBalance = card.Balance, subscription = sub });
        }

        [HttpPost("cards/{cardId}/recharge")]
        [Authorize(Roles = "Passenger")]
        public async Task<IActionResult> RechargeCard(int cardId, [FromBody] decimal amount)
        {
            if (amount <= 0) return BadRequest(new { message = "Invalid amount." });

            var card = await _context.SmartCards.FindAsync(cardId);
            if (card == null) return NotFound(new { message = "Card not found." });
            if (card.UserId != CurrentUserId) return NoPermission();

            card.Balance += amount;
            await _context.SaveChangesAsync();
            return Ok(new { cardId = card.CardId, newBalance = card.Balance });
        }

        [HttpPost("validate-ticket")]
        [Authorize(Roles = "Staff,Admin")]
        public async Task<IActionResult> ValidateTicket([FromBody] ValidateDto dto)
        {
            if (!await Allowed(a => a.CanValidateTickets)) return NoPermission();

            if (string.IsNullOrWhiteSpace(dto.TicketCode))
                return BadRequest(new { valid = false, message = "Enter ticket code." });

            var code = dto.TicketCode.Trim().ToUpper();
            var trip = await _context.Trips.FirstOrDefaultAsync(t => t.TicketCode == code);

            if (trip == null)
                return NotFound(new { valid = false, message = "Ticket code not found in system." });

            if (trip.RemainingUses <= 0)
                return BadRequest(new { valid = false, message = "Access Denied: Ticket already used." });

            trip.RemainingUses -= 1;
            await _context.SaveChangesAsync();

            return Ok(new
            {
                valid = true,
                userId = trip.UserId,
                passenger = (await _context.Users.FindAsync(trip.UserId))?.Name,
                message = $"Gate Opened ({trip.TripType}). Remaining uses: {trip.RemainingUses}",
                remainingUses = trip.RemainingUses
            });
        }

        [HttpGet("tickets")]
        [Authorize(Roles = "Staff,Admin")]
        public async Task<IActionResult> GetAllTickets()
        {
            if (!await Allowed(a => a.CanViewTickets)) return NoPermission();

            bool isAdmin = User.IsInRole("Admin");
            var stations = await _context.Stations.ToDictionaryAsync(s => s.StationId, s => s.StationName);
            var users = await _context.Users.ToDictionaryAsync(u => u.UserId);
            var trips = await _context.Trips.OrderByDescending(t => t.TripDate).ToListAsync();

            return Ok(trips.Select(t => new
            {
                ticketCode = t.TicketCode,
                passenger = users.GetValueOrDefault(t.UserId)?.Name ?? "Unknown",
                email = isAdmin ? users.GetValueOrDefault(t.UserId)?.Email : null,
                from = stations.GetValueOrDefault(t.StartStationId, "Unknown"),
                to = stations.GetValueOrDefault(t.EndStationId, "Unknown"),
                tripType = t.TripType,
                fare = isAdmin ? (decimal?)t.FareAmount : null,
                remainingUses = t.RemainingUses,
                status = t.RemainingUses > 0 ? "Active" : "Used",
                date = t.TripDate.ToLocalTime().ToString("yyyy-MM-dd HH:mm")
            }));
        }

        [HttpGet("staff/stats")]
        [Authorize(Roles = "Admin")]
        public async Task<IActionResult> GetStaffStats()
        {
            var totalTickets = await _context.Trips.CountAsync();
            var totalRevenue = (await _context.Trips.Select(t => t.FareAmount).ToListAsync()).Sum();
            var subRevenue = (await _context.Subscriptions.Select(s => s.PricePaid).ToListAsync()).Sum();
            var activeStations = await _context.Stations.CountAsync(s => s.IsActive);
            var totalUsers = await _context.Users.CountAsync(u => u.Role == "Passenger");

            return Ok(new
            {
                totalTickets,
                totalRevenue = totalRevenue + subRevenue,
                activeStations,
                totalUsers
            });
        }
    }

    public class RegisterDto
    {
        public string FullName { get; set; } = string.Empty;
        public string Email { get; set; } = string.Empty;
        public string PasswordHash { get; set; } = string.Empty;
        public string Role { get; set; } = "Passenger";
        public string? SecurityQuestion { get; set; }
        public string? SecurityAnswer { get; set; }
    }

    public class LoginDto
    {
        public string Email { get; set; } = string.Empty;
        public string PasswordHash { get; set; } = string.Empty;
    }

    public class BookTripDto
    {
        public int UserId { get; set; }
        public int StartStationId { get; set; }
        public int EndStationId { get; set; }
        public string TripType { get; set; } = "OneWay";
        public string PaymentMethod { get; set; } = "Wallet";
        public string? VisaNumber { get; set; }
    }

    public class BuySubDto
    {
        public int UserId { get; set; }
        public string PlanName { get; set; } = "Monthly";
    }

    public class ValidateDto
    {
        public string TicketCode { get; set; } = string.Empty;
    }
}

namespace SmartMetro.API.Controllers
{
    [Route("api/[controller]")]
    [ApiController]
    public class FeaturesController : ControllerBase
    {
        private readonly AppDbContext _context;
        private readonly ExtrasDbContext _extras;

        public FeaturesController(AppDbContext context, ExtrasDbContext extras)
        {
            _context = context;
            _extras = extras;
        }

        private int CurrentUserId => int.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);

        public static string NormalizeAnswer(string answer) => answer.Trim().ToLowerInvariant();

        private static bool ValidPhoto(string? data) =>
            data != null && data.Length <= 400_000 &&
            Regex.IsMatch(data, @"^data:image/(jpeg|png);base64,[A-Za-z0-9+/]+={0,2}$");


        [HttpPost("forgot/question")]
        public async Task<IActionResult> ForgotQuestion([FromBody] ForgotDto dto)
        {
            var email = (dto.Email ?? "").Trim().ToLower();
            var user = await _context.Users.FirstOrDefaultAsync(u => u.Email.ToLower() == email);
            var s = user == null ? null : await _extras.UserSecurity.FindAsync(user.UserId);
            if (s == null || s.Question == "")
                return BadRequest(new { message = "Password recovery is not available for this email. Contact the administrator." });
            return Ok(new { question = s.Question });
        }

        [HttpPost("forgot/reset")]
        public async Task<IActionResult> ForgotReset([FromBody] ForgotDto dto)
        {
            var email = (dto.Email ?? "").Trim().ToLower();
            var user = await _context.Users.FirstOrDefaultAsync(u => u.Email.ToLower() == email);
            var s = user == null ? null : await _extras.UserSecurity.FindAsync(user.UserId);
            if (user == null || s == null || s.Question == "")
                return BadRequest(new { message = "Password recovery is not available for this email. Contact the administrator." });
            if (s.IsLocked)
                return BadRequest(new { message = "Too many attempts. Try again after 15 minutes." });
            if ((dto.NewPassword ?? "").Length < 6)
                return BadRequest(new { message = "Password must be at least 6 characters." });

            if (!MetroController.VerifyPassword(NormalizeAnswer(dto.Answer ?? ""), s.AnswerHash))
            {
                s.Fail();
                await _extras.SaveChangesAsync();
                return BadRequest(new { message = "The answer is not correct." });
            }

            user.PasswordHash = MetroController.HashPassword(dto.NewPassword!);
            s.Reset();
            await _context.SaveChangesAsync();
            await _extras.SaveChangesAsync();
            return Ok(new { done = true });
        }


        [HttpGet("me")]
        [Authorize]
        public async Task<IActionResult> Me()
        {
            var user = await _context.Users.FindAsync(CurrentUserId);
            if (user == null) return NotFound();
            var s = await _extras.UserSecurity.FindAsync(user.UserId);
            return Ok(new { name = user.Name, email = user.Email, phone = user.Phone, question = s?.Question ?? "" });
        }

        [HttpPut("me")]
        [Authorize]
        public async Task<IActionResult> UpdateMe([FromBody] ProfileDto dto)
        {
            var user = await _context.Users.FindAsync(CurrentUserId);
            if (user == null) return NotFound();
            var name = (dto.Name ?? "").Trim();
            var phone = (dto.Phone ?? "").Trim();
            if (name == "") return BadRequest(new { message = "Name is required." });
            if (phone != "" && !Regex.IsMatch(phone, @"^01[0125][0-9]{8}$"))
                return BadRequest(new { message = "Enter a valid Egyptian mobile number." });

            user.Name = name;
            user.Phone = phone;
            await _context.SaveChangesAsync();
            return Ok(new { name });
        }

        [HttpPut("me/security")]
        [Authorize]
        public async Task<IActionResult> UpdateSecurity([FromBody] SecurityDto dto)
        {
            var user = await _context.Users.FindAsync(CurrentUserId);
            if (user == null) return NotFound();
            var s = await _extras.SecurityFor(user.UserId);
            if (s.IsLocked)
                return BadRequest(new { message = "Too many attempts. Try again after 15 minutes." });

            if (!MetroController.VerifyPassword(dto.CurrentPassword ?? "", user.PasswordHash))
            {
                s.Fail();
                await _extras.SaveChangesAsync();
                return BadRequest(new { message = "The current password is not correct." });
            }

            if (!string.IsNullOrEmpty(dto.NewPassword))
            {
                if (dto.NewPassword.Length < 6)
                    return BadRequest(new { message = "Password must be at least 6 characters." });
                user.PasswordHash = MetroController.HashPassword(dto.NewPassword);
            }

            if (!string.IsNullOrWhiteSpace(dto.Answer))
            {
                if (string.IsNullOrWhiteSpace(dto.Question))
                    return BadRequest(new { message = "Choose a security question." });
                s.Question = dto.Question.Trim();
                s.AnswerHash = MetroController.HashPassword(NormalizeAnswer(dto.Answer));
            }

            s.Reset();
            await _context.SaveChangesAsync();
            await _extras.SaveChangesAsync();
            return Ok(new { done = true });
        }


        [HttpGet("photo/{userId}")]
        [Authorize]
        public async Task<IActionResult> GetPhoto(int userId)
        {
            if (userId != CurrentUserId && !User.IsInRole("Admin") && !User.IsInRole("Staff")) return Forbid();
            var p = await _extras.UserPhotos.FindAsync(userId);
            return Ok(new { data = p?.Data });
        }

        [HttpGet("photos")]
        [Authorize(Roles = "Admin")]
        public async Task<IActionResult> GetPhotos() => Ok(await _extras.UserPhotos.ToListAsync());

        [HttpPut("photo")]
        [Authorize]
        public async Task<IActionResult> SavePhoto([FromBody] PhotoDto dto)
        {
            var id = CurrentUserId;
            var p = await _extras.UserPhotos.FindAsync(id);
            if (string.IsNullOrEmpty(dto.Data))
            {
                if (p != null) _extras.UserPhotos.Remove(p);
            }
            else
            {
                if (!ValidPhoto(dto.Data)) return BadRequest(new { message = "Choose a valid image file." });
                if (p == null) _extras.UserPhotos.Add(new UserPhoto { UserId = id, Data = dto.Data });
                else p.Data = dto.Data;
            }
            await _extras.SaveChangesAsync();
            return Ok(new { done = true });
        }

        [HttpGet("station-photos")]
        public async Task<IActionResult> StationPhotos() => Ok(await _extras.StationPhotos.ToListAsync());

        [HttpPut("station-photos/{stationId}")]
        [Authorize(Roles = "Admin")]
        public async Task<IActionResult> SaveStationPhoto(int stationId, [FromBody] PhotoDto dto)
        {
            if (await _context.Stations.FindAsync(stationId) == null)
                return NotFound(new { message = "Station not found." });
            if (!ValidPhoto(dto.Data)) return BadRequest(new { message = "Choose a valid image file." });

            var p = await _extras.StationPhotos.FindAsync(stationId);
            if (p == null) _extras.StationPhotos.Add(new StationPhoto { StationId = stationId, Data = dto.Data! });
            else p.Data = dto.Data!;
            await _extras.SaveChangesAsync();
            return Ok(new { done = true });
        }


        [HttpPost("reports")]
        [Authorize(Roles = "Passenger,Staff")]
        public async Task<IActionResult> AddReport([FromBody] ReportDto dto)
        {
            var details = (dto.Details ?? "").Trim();
            if (details.Length < 5 || details.Length > 1000)
                return BadRequest(new { message = "Describe the problem in 5 to 1000 characters." });

            _extras.FaultReports.Add(new FaultReport
            {
                UserId = CurrentUserId,
                Category = (dto.Category ?? "Other").Trim(),
                StationName = (dto.StationName ?? "").Trim(),
                Details = details
            });
            await _extras.SaveChangesAsync();
            return Ok(new { done = true });
        }

        [HttpGet("reports")]
        [Authorize]
        public async Task<IActionResult> GetReports()
        {
            var query = _extras.FaultReports.AsQueryable();
            if (!User.IsInRole("Admin"))
            {
                var me = CurrentUserId;
                query = query.Where(r => r.UserId == me);
            }
            var list = await query.OrderByDescending(r => r.FaultReportId).ToListAsync();
            var users = await _context.Users.ToDictionaryAsync(u => u.UserId);

            return Ok(list.Select(r => new
            {
                id = r.FaultReportId,
                by = users.GetValueOrDefault(r.UserId)?.Name ?? "Unknown",
                role = users.GetValueOrDefault(r.UserId)?.Role ?? "",
                category = r.Category,
                station = r.StationName,
                details = r.Details,
                status = r.Status,
                reply = r.Reply,
                date = DateTime.SpecifyKind(r.CreatedAt, DateTimeKind.Utc).ToLocalTime().ToString("yyyy-MM-dd HH:mm")
            }));
        }

        [HttpPut("reports/{id}")]
        [Authorize(Roles = "Admin")]
        public async Task<IActionResult> UpdateReport(int id, [FromBody] ReportUpdateDto dto)
        {
            var report = await _extras.FaultReports.FindAsync(id);
            if (report == null) return NotFound(new { message = "Report not found." });
            if (dto.Status is not ("Open" or "In progress" or "Resolved"))
                return BadRequest(new { message = "Invalid status." });

            report.Status = dto.Status;
            report.Reply = (dto.Reply ?? "").Trim();
            await _extras.SaveChangesAsync();
            return Ok(new { done = true });
        }


        [HttpGet("charts")]
        [Authorize(Roles = "Admin")]
        public async Task<IActionResult> Charts()
        {
            var trips = await _context.Trips.ToListAsync();
            var names = await _context.Stations.ToDictionaryAsync(s => s.StationId, s => s.StationName);
            var today = DateTime.Now.Date;

            var days = Enumerable.Range(0, 14).Select(i => today.AddDays(i - 13)).Select(day =>
            {
                var list = trips.Where(t => DateTime.SpecifyKind(t.TripDate, DateTimeKind.Utc).ToLocalTime().Date == day).ToList();
                return new { day = day.ToString("MM-dd"), tickets = list.Count, revenue = list.Sum(t => t.FareAmount) };
            });

            var top = trips.SelectMany(t => new[] { t.StartStationId, t.EndStationId })
                .GroupBy(id => id)
                .OrderByDescending(g => g.Count())
                .Take(5)
                .Select(g => new { station = names.GetValueOrDefault(g.Key, "Unknown"), count = g.Count() });

            return Ok(new { days, top });
        }
    }

    public class ForgotDto
    {
        public string? Email { get; set; }
        public string? Answer { get; set; }
        public string? NewPassword { get; set; }
    }

    public class ProfileDto
    {
        public string? Name { get; set; }
        public string? Phone { get; set; }
    }

    public class SecurityDto
    {
        public string? CurrentPassword { get; set; }
        public string? NewPassword { get; set; }
        public string? Question { get; set; }
        public string? Answer { get; set; }
    }

    public class PhotoDto { public string? Data { get; set; } }

    public class ReportDto
    {
        public string? Category { get; set; }
        public string? StationName { get; set; }
        public string? Details { get; set; }
    }

    public class ReportUpdateDto
    {
        public string Status { get; set; } = "Open";
        public string? Reply { get; set; }
    }
}

namespace SmartMetro.API.Data
{
    public class ExtrasDbContext : DbContext
    {
        public ExtrasDbContext(DbContextOptions<ExtrasDbContext> options) : base(options) { }

        public DbSet<UserSecurity> UserSecurity => Set<UserSecurity>();
        public DbSet<UserPhoto> UserPhotos => Set<UserPhoto>();
        public DbSet<StationPhoto> StationPhotos => Set<StationPhoto>();
        public DbSet<FaultReport> FaultReports => Set<FaultReport>();

        public void EnsureTables()
        {
            Database.ExecuteSqlRaw(@"CREATE TABLE IF NOT EXISTS UserSecurity (
                UserId INTEGER NOT NULL PRIMARY KEY, Question TEXT NOT NULL, AnswerHash TEXT NOT NULL,
                FailedAttempts INTEGER NOT NULL, LockedUntil TEXT NULL)");
            Database.ExecuteSqlRaw(@"CREATE TABLE IF NOT EXISTS UserPhotos (
                UserId INTEGER NOT NULL PRIMARY KEY, Data TEXT NOT NULL)");
            Database.ExecuteSqlRaw(@"CREATE TABLE IF NOT EXISTS StationPhotos (
                StationId INTEGER NOT NULL PRIMARY KEY, Data TEXT NOT NULL)");
            Database.ExecuteSqlRaw(@"CREATE TABLE IF NOT EXISTS FaultReports (
                FaultReportId INTEGER NOT NULL PRIMARY KEY AUTOINCREMENT, UserId INTEGER NOT NULL,
                Category TEXT NOT NULL, StationName TEXT NOT NULL, Details TEXT NOT NULL,
                Status TEXT NOT NULL, Reply TEXT NOT NULL, CreatedAt TEXT NOT NULL)");
        }

        public async Task<UserSecurity> SecurityFor(int userId)
        {
            var s = await UserSecurity.FindAsync(userId);
            if (s == null)
            {
                s = new UserSecurity { UserId = userId };
                UserSecurity.Add(s);
            }
            return s;
        }
    }

    public class UserSecurity
    {
        [Key, DatabaseGenerated(DatabaseGeneratedOption.None)]
        public int UserId { get; set; }
        public string Question { get; set; } = string.Empty;
        public string AnswerHash { get; set; } = string.Empty;
        public int FailedAttempts { get; set; }
        public DateTime? LockedUntil { get; set; }

        [NotMapped]
        public bool IsLocked => LockedUntil != null && LockedUntil > DateTime.UtcNow;

        public void Fail()
        {
            if (++FailedAttempts >= 5)
            {
                LockedUntil = DateTime.UtcNow.AddMinutes(15);
                FailedAttempts = 0;
            }
        }

        public void Reset()
        {
            FailedAttempts = 0;
            LockedUntil = null;
        }
    }

    public class UserPhoto
    {
        [Key, DatabaseGenerated(DatabaseGeneratedOption.None)]
        public int UserId { get; set; }
        public string Data { get; set; } = string.Empty;
    }

    public class StationPhoto
    {
        [Key, DatabaseGenerated(DatabaseGeneratedOption.None)]
        public int StationId { get; set; }
        public string Data { get; set; } = string.Empty;
    }

    public class FaultReport
    {
        [Key]
        public int FaultReportId { get; set; }
        public int UserId { get; set; }
        public string Category { get; set; } = string.Empty;
        public string StationName { get; set; } = string.Empty;
        public string Details { get; set; } = string.Empty;
        public string Status { get; set; } = "Open";
        public string Reply { get; set; } = string.Empty;
        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    }
}
