using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SmartMetro.API.Data;
using SmartMetro.API.Models;

namespace SmartMetro.API.Controllers
{
    [Route("api/[controller]")]
    [ApiController]
    [Authorize(Roles = "Admin")]
    public class AdminController : ControllerBase
    {
        private readonly AppDbContext _context;
        private readonly AdminDbContext _admin;

        public AdminController(AppDbContext context, AdminDbContext admin)
        {
            _context = context;
            _admin = admin;
        }


        [HttpGet("users")]
        public async Task<IActionResult> GetUsers()
        {
            var users = await _context.Users.OrderBy(u => u.UserId).ToListAsync();
            var access = await _admin.UserAccess.ToDictionaryAsync(a => a.UserId);

            return Ok(users.Select(u =>
            {
                var a = access.GetValueOrDefault(u.UserId) ?? new UserAccess { UserId = u.UserId };
                return new
                {
                    userId = u.UserId,
                    name = u.Name,
                    email = u.Email,
                    role = u.Role,
                    isDisabled = a.IsDisabled,
                    canValidateTickets = a.CanValidateTickets,
                    canViewTickets = a.CanViewTickets,
                    canViewStations = a.CanViewStations
                };
            }));
        }

        [HttpPost("staff")]
        public async Task<IActionResult> CreateStaff([FromBody] StaffDto dto)
        {
            if (string.IsNullOrWhiteSpace(dto.Name) || string.IsNullOrWhiteSpace(dto.Email) || string.IsNullOrWhiteSpace(dto.Password))
                return BadRequest(new { message = "Name, email and password are required." });
            if (dto.Password.Length < 6)
                return BadRequest(new { message = "Password must be at least 6 characters." });

            var email = dto.Email.Trim().ToLower();
            if (await _context.Users.AnyAsync(u => u.Email.ToLower() == email))
                return BadRequest(new { message = "This email is already registered." });

            var user = new User
            {
                Name = dto.Name.Trim(),
                Email = email,
                PasswordHash = MetroController.HashPassword(dto.Password),
                Role = "Staff"
            };
            _context.Users.Add(user);
            await _context.SaveChangesAsync();

            var access = await GetOrCreateAccess(user.UserId);
            access.IsDisabled = false;
            access.CanValidateTickets = true;
            access.CanViewTickets = true;
            access.CanViewStations = true;
            await _admin.SaveChangesAsync();

            return Ok(new { userId = user.UserId });
        }

        [HttpPut("users/{id}")]
        public async Task<IActionResult> UpdateUser(int id, [FromBody] StaffDto dto)
        {
            var user = await _context.Users.FindAsync(id);
            if (user == null) return NotFound(new { message = "User not found." });
            if (user.Role == "Admin") return BadRequest(new { message = "Admin accounts cannot be changed here." });
            if (string.IsNullOrWhiteSpace(dto.Name) || string.IsNullOrWhiteSpace(dto.Email))
                return BadRequest(new { message = "Name and email are required." });

            var email = dto.Email.Trim().ToLower();
            if (await _context.Users.AnyAsync(u => u.UserId != id && u.Email.ToLower() == email))
                return BadRequest(new { message = "This email is already registered." });

            if (!string.IsNullOrWhiteSpace(dto.Password))
            {
                if (dto.Password.Length < 6)
                    return BadRequest(new { message = "Password must be at least 6 characters." });
                user.PasswordHash = MetroController.HashPassword(dto.Password);
            }

            user.Name = dto.Name.Trim();
            user.Email = email;
            await _context.SaveChangesAsync();
            return Ok(new { userId = user.UserId });
        }

        [HttpPut("users/{id}/permissions")]
        public async Task<IActionResult> SetPermissions(int id, [FromBody] PermissionsDto dto)
        {
            var user = await _context.Users.FindAsync(id);
            if (user == null) return NotFound(new { message = "User not found." });
            if (user.Role != "Staff") return BadRequest(new { message = "Permissions apply to staff accounts only." });

            var access = await GetOrCreateAccess(id);
            access.CanValidateTickets = dto.CanValidateTickets;
            access.CanViewTickets = dto.CanViewTickets;
            access.CanViewStations = dto.CanViewStations;
            await _admin.SaveChangesAsync();
            return Ok(new { userId = id });
        }

        [HttpPut("users/{id}/toggle")]
        public async Task<IActionResult> ToggleUser(int id)
        {
            var user = await _context.Users.FindAsync(id);
            if (user == null) return NotFound(new { message = "User not found." });
            if (user.Role == "Admin") return BadRequest(new { message = "Admin accounts cannot be disabled." });

            var access = await GetOrCreateAccess(id);
            access.IsDisabled = !access.IsDisabled;
            await _admin.SaveChangesAsync();
            return Ok(new { userId = id, isDisabled = access.IsDisabled });
        }

        [HttpDelete("users/{id}")]
        public async Task<IActionResult> DeleteUser(int id)
        {
            var user = await _context.Users.FindAsync(id);
            if (user == null) return NotFound(new { message = "User not found." });
            if (user.Role == "Admin") return BadRequest(new { message = "Admin accounts cannot be deleted." });

            if (await _context.Trips.AnyAsync(t => t.UserId == id) ||
                await _context.Subscriptions.AnyAsync(s => s.UserId == id))
                return BadRequest(new { message = "This user has tickets or passes. Disable the account instead." });

            var cards = await _context.SmartCards.Where(c => c.UserId == id).ToListAsync();
            _context.SmartCards.RemoveRange(cards);
            _context.Users.Remove(user);
            await _context.SaveChangesAsync();

            var access = await _admin.UserAccess.FindAsync(id);
            if (access != null)
            {
                _admin.UserAccess.Remove(access);
                await _admin.SaveChangesAsync();
            }
            return Ok(new { deleted = id });
        }

        private async Task<UserAccess> GetOrCreateAccess(int userId)
        {
            var access = await _admin.UserAccess.FindAsync(userId);
            if (access == null)
            {
                access = new UserAccess { UserId = userId };
                _admin.UserAccess.Add(access);
            }
            return access;
        }


        [HttpPost("stations")]
        public async Task<IActionResult> AddStation([FromBody] StationDto dto)
        {
            var error = await ValidateStation(dto);
            if (error != null) return BadRequest(new { message = error });

            var station = new Station
            {
                StationName = dto.StationName.Trim(),
                LineNumber = dto.LineNumber,
                InterchangeLine = dto.InterchangeLine,
                IsActive = true
            };
            _context.Stations.Add(station);
            await _context.SaveChangesAsync();
            return Ok(station);
        }

        [HttpPut("stations/{id}")]
        public async Task<IActionResult> UpdateStation(int id, [FromBody] StationDto dto)
        {
            var station = await _context.Stations.FindAsync(id);
            if (station == null) return NotFound(new { message = "Station not found." });

            var error = await ValidateStation(dto);
            if (error != null) return BadRequest(new { message = error });

            station.StationName = dto.StationName.Trim();
            station.LineNumber = dto.LineNumber;
            station.InterchangeLine = dto.InterchangeLine;
            await _context.SaveChangesAsync();
            return Ok(station);
        }

        [HttpPut("stations/{id}/toggle")]
        public async Task<IActionResult> ToggleStation(int id)
        {
            var station = await _context.Stations.FindAsync(id);
            if (station == null) return NotFound(new { message = "Station not found." });

            station.IsActive = !station.IsActive;
            await _context.SaveChangesAsync();
            return Ok(new { stationId = id, isActive = station.IsActive });
        }

        [HttpDelete("stations/{id}")]
        public async Task<IActionResult> DeleteStation(int id)
        {
            var station = await _context.Stations.FindAsync(id);
            if (station == null) return NotFound(new { message = "Station not found." });

            if (await _context.Trips.AnyAsync(t => t.StartStationId == id || t.EndStationId == id))
                return BadRequest(new { message = "This station appears in booked tickets. Disable it instead." });

            _context.Stations.Remove(station);
            await _context.SaveChangesAsync();
            return Ok(new { deleted = id });
        }

        private async Task<string?> ValidateStation(StationDto dto)
        {
            if (string.IsNullOrWhiteSpace(dto.StationName)) return "Station name is required.";
            if (await _admin.MetroLines.FindAsync(dto.LineNumber) == null) return "Choose an existing metro line.";
            if (dto.InterchangeLine != 0)
            {
                if (dto.InterchangeLine == dto.LineNumber) return "Interchange line must be a different line.";
                if (await _admin.MetroLines.FindAsync(dto.InterchangeLine) == null) return "Interchange line does not exist.";
            }
            return null;
        }

        [HttpPost("lines")]
        public async Task<IActionResult> AddLine([FromBody] LineDto dto)
        {
            if (dto.LineNumber <= 0 || string.IsNullOrWhiteSpace(dto.Name))
                return BadRequest(new { message = "Line number and name are required." });
            if (await _admin.MetroLines.FindAsync(dto.LineNumber) != null)
                return BadRequest(new { message = "This line number already exists." });

            var line = new MetroLine { LineNumber = dto.LineNumber, Name = dto.Name.Trim(), IsActive = true };
            _admin.MetroLines.Add(line);
            await _admin.SaveChangesAsync();
            return Ok(line);
        }

        [HttpPut("lines/{number}")]
        public async Task<IActionResult> RenameLine(int number, [FromBody] LineDto dto)
        {
            var line = await _admin.MetroLines.FindAsync(number);
            if (line == null) return NotFound(new { message = "Line not found." });
            if (string.IsNullOrWhiteSpace(dto.Name)) return BadRequest(new { message = "Line name is required." });

            line.Name = dto.Name.Trim();
            await _admin.SaveChangesAsync();
            return Ok(line);
        }

        [HttpPut("lines/{number}/toggle")]
        public async Task<IActionResult> ToggleLine(int number)
        {
            var line = await _admin.MetroLines.FindAsync(number);
            if (line == null) return NotFound(new { message = "Line not found." });

            line.IsActive = !line.IsActive;
            await _admin.SaveChangesAsync();
            return Ok(line);
        }

        [HttpDelete("lines/{number}")]
        public async Task<IActionResult> DeleteLine(int number)
        {
            var line = await _admin.MetroLines.FindAsync(number);
            if (line == null) return NotFound(new { message = "Line not found." });

            if (await _context.Stations.AnyAsync(s => s.LineNumber == number || s.InterchangeLine == number))
                return BadRequest(new { message = "Stations still use this line. Move or delete them first." });

            _admin.MetroLines.Remove(line);
            await _admin.SaveChangesAsync();
            return Ok(new { deleted = number });
        }
    }

    public class StaffDto
    {
        public string Name { get; set; } = string.Empty;
        public string Email { get; set; } = string.Empty;
        public string? Password { get; set; }
    }

    public class PermissionsDto
    {
        public bool CanValidateTickets { get; set; }
        public bool CanViewTickets { get; set; }
        public bool CanViewStations { get; set; }
    }

    public class StationDto
    {
        public string StationName { get; set; } = string.Empty;
        public int LineNumber { get; set; }
        public int InterchangeLine { get; set; }
    }

    public class LineDto
    {
        public int LineNumber { get; set; }
        public string Name { get; set; } = string.Empty;
    }
}
