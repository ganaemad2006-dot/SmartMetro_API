using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.EntityFrameworkCore;
using Scalar.AspNetCore;
using SmartMetro.API.Controllers;
using SmartMetro.API.Data;
using SmartMetro.API.Models;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddControllers();
builder.Services.AddOpenApi();
builder.Services.AddDbContext<AppDbContext>(options =>
    options.UseSqlite(builder.Configuration.GetConnectionString("DefaultConnection")));
builder.Services.AddDbContext<AdminDbContext>(options =>
    options.UseSqlite(builder.Configuration.GetConnectionString("DefaultConnection")));

builder.Services.AddDbContext<ExtrasDbContext>(options =>
    options.UseSqlite(builder.Configuration.GetConnectionString("DefaultConnection")));

builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
    .AddCookie(options =>
    {
        options.Cookie.Name = "SmartMetro.Auth";
        options.Cookie.HttpOnly = true;
        options.Cookie.SameSite = SameSiteMode.Strict;
        options.ExpireTimeSpan = TimeSpan.FromHours(8);

        options.Events.OnRedirectToLogin = ctx => { ctx.Response.StatusCode = 401; return Task.CompletedTask; };
        options.Events.OnRedirectToAccessDenied = ctx => { ctx.Response.StatusCode = 403; return Task.CompletedTask; };

        options.Events.OnValidatePrincipal = async ctx =>
        {
            var services = ctx.HttpContext.RequestServices;
            var id = int.Parse(ctx.Principal!.FindFirstValue(ClaimTypes.NameIdentifier)!);
            var user = await services.GetRequiredService<AppDbContext>().Users.FindAsync(id);
            var access = await services.GetRequiredService<AdminDbContext>().UserAccess.FindAsync(id);

            if (user == null || access?.IsDisabled == true || !ctx.Principal!.IsInRole(user.Role))
            {
                ctx.RejectPrincipal();
                await ctx.HttpContext.SignOutAsync();
            }
        };
    });
builder.Services.AddAuthorization();

var app = builder.Build();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
    app.MapScalarApiReference();
}

app.UseDefaultFiles();
app.UseStaticFiles();
app.UseAuthentication();
app.UseAuthorization();
app.MapControllers();

using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
    db.Database.EnsureCreated();

    if (!db.Stations.Any())
    {
        var stations = new List<Station>
        {
            // Line 1 (Helwan - New El-Marg)
            new() { StationName = "Helwan", LineNumber = 1 },
            new() { StationName = "Ain Helwan", LineNumber = 1 },
            new() { StationName = "Helwan University", LineNumber = 1 },
            new() { StationName = "Wadi Hof", LineNumber = 1 },
            new() { StationName = "Hadayek Helwan", LineNumber = 1 },
            new() { StationName = "El-Maasara", LineNumber = 1 },
            new() { StationName = "Tora El-Asmant", LineNumber = 1 },
            new() { StationName = "Kozzika", LineNumber = 1 },
            new() { StationName = "Tora El-Balad", LineNumber = 1 },
            new() { StationName = "Sakanat El-Maadi", LineNumber = 1 },
            new() { StationName = "Maadi", LineNumber = 1 },
            new() { StationName = "Hadayek El-Maadi", LineNumber = 1 },
            new() { StationName = "Dar El-Salam", LineNumber = 1 },
            new() { StationName = "El-Zahraa", LineNumber = 1 },
            new() { StationName = "Mar Girgis", LineNumber = 1 },
            new() { StationName = "El-Malek El-Saleh", LineNumber = 1 },
            new() { StationName = "Al-Sayeda Zeinab", LineNumber = 1 },
            new() { StationName = "Saad Zaghloul", LineNumber = 1 },
            new() { StationName = "Sadat", LineNumber = 1, InterchangeLine = 2 },
            new() { StationName = "Nasser", LineNumber = 1, InterchangeLine = 3 },
            new() { StationName = "Orabi", LineNumber = 1 },
            new() { StationName = "Al-Shohadaa", LineNumber = 1, InterchangeLine = 2 },
            new() { StationName = "Ghamra", LineNumber = 1 },
            new() { StationName = "El-Demerdash", LineNumber = 1 },
            new() { StationName = "Manshiet El-Sadr", LineNumber = 1 },
            new() { StationName = "Kobri El-Qobba", LineNumber = 1 },
            new() { StationName = "Hammamat El-Qobba", LineNumber = 1 },
            new() { StationName = "Saray El-Qobba", LineNumber = 1 },
            new() { StationName = "Hadayek El-Zaitoun", LineNumber = 1 },
            new() { StationName = "Helmeyet El-Zaitoun", LineNumber = 1 },
            new() { StationName = "El-Matareyya", LineNumber = 1 },
            new() { StationName = "Ain Shams", LineNumber = 1 },
            new() { StationName = "Ezbet El-Nakhl", LineNumber = 1 },
            new() { StationName = "El-Marg", LineNumber = 1 },
            new() { StationName = "New El-Marg", LineNumber = 1 },

            // Line 2 (Shubra El-Kheima - El-Mounib)
            new() { StationName = "Shubra El-Kheima", LineNumber = 2 },
            new() { StationName = "Koliet El-Zeraa", LineNumber = 2 },
            new() { StationName = "Mezallat", LineNumber = 2 },
            new() { StationName = "Khalafawy", LineNumber = 2 },
            new() { StationName = "St. Teresa", LineNumber = 2 },
            new() { StationName = "Rod El-Farag", LineNumber = 2 },
            new() { StationName = "Masarra", LineNumber = 2 },
            new() { StationName = "Al-Shohadaa (Line 2)", LineNumber = 2, InterchangeLine = 1 },
            new() { StationName = "Attaba", LineNumber = 2, InterchangeLine = 3 },
            new() { StationName = "Mohamed Naguib", LineNumber = 2 },
            new() { StationName = "Sadat (Line 2)", LineNumber = 2, InterchangeLine = 1 },
            new() { StationName = "Opera", LineNumber = 2 },
            new() { StationName = "Dokki", LineNumber = 2 },
            new() { StationName = "El-Bohoth", LineNumber = 2 },
            new() { StationName = "Cairo University", LineNumber = 2, InterchangeLine = 3 },
            new() { StationName = "Faisal", LineNumber = 2 },
            new() { StationName = "Giza", LineNumber = 2 },
            new() { StationName = "Omm El-Masryeen", LineNumber = 2 },
            new() { StationName = "Sakiat Mekky", LineNumber = 2 },
            new() { StationName = "El-Mounib", LineNumber = 2 },

            // Line 3 (Adly Mansour - Kit Kat - Rod El-Farag / Cairo Univ)
            new() { StationName = "Adly Mansour", LineNumber = 3 },
            new() { StationName = "El-Haykestep", LineNumber = 3 },
            new() { StationName = "Omar Ibn El-Khattab", LineNumber = 3 },
            new() { StationName = "Qobaa", LineNumber = 3 },
            new() { StationName = "Hesham Barakat", LineNumber = 3 },
            new() { StationName = "El-Nozha", LineNumber = 3 },
            new() { StationName = "Nadi El-Shams", LineNumber = 3 },
            new() { StationName = "Alf Maskan", LineNumber = 3 },
            new() { StationName = "Heliopolis", LineNumber = 3 },
            new() { StationName = "Haroun", LineNumber = 3 },
            new() { StationName = "Al-Ahram", LineNumber = 3 },
            new() { StationName = "Koleyet El-Banat", LineNumber = 3 },
            new() { StationName = "Stadium", LineNumber = 3 },
            new() { StationName = "Fair Zone", LineNumber = 3 },
            new() { StationName = "Abbassiya", LineNumber = 3 },
            new() { StationName = "Abdou Pasha", LineNumber = 3 },
            new() { StationName = "El-Geish", LineNumber = 3 },
            new() { StationName = "Bab El-Shaaria", LineNumber = 3 },
            new() { StationName = "Attaba (Line 3)", LineNumber = 3, InterchangeLine = 2 },
            new() { StationName = "Nasser (Line 3)", LineNumber = 3, InterchangeLine = 1 },
            new() { StationName = "Maspero", LineNumber = 3 },
            new() { StationName = "Safaa Hegazy", LineNumber = 3 },
            new() { StationName = "Kit Kat", LineNumber = 3 },
            new() { StationName = "Sudan", LineNumber = 3 },
            new() { StationName = "Imbaba", LineNumber = 3 },
            new() { StationName = "El-Bohy", LineNumber = 3 },
            new() { StationName = "El-Qawmia", LineNumber = 3 },
            new() { StationName = "Ring Road", LineNumber = 3 },
            new() { StationName = "Rod El-Farag Corridor", LineNumber = 3 },
            new() { StationName = "Tawfikia", LineNumber = 3 },
            new() { StationName = "Wadi El-Nil", LineNumber = 3 },
            new() { StationName = "Gamaet El-Dowal", LineNumber = 3 },
            new() { StationName = "Boulak El-Dakrour", LineNumber = 3 },
            new() { StationName = "Cairo University (Line 3)", LineNumber = 3, InterchangeLine = 2 }
        };

        db.Stations.AddRange(stations);
        db.SaveChanges();
    }

    scope.ServiceProvider.GetRequiredService<AdminDbContext>().EnsureTables();
    scope.ServiceProvider.GetRequiredService<ExtrasDbContext>().EnsureTables();

    if (!db.Users.Any(u => u.Role == "Admin"))
    {
        var email = app.Configuration["AdminAccount:Email"]?.Trim().ToLower();
        var password = app.Configuration["AdminAccount:Password"];

        if (string.IsNullOrWhiteSpace(email) || string.IsNullOrWhiteSpace(password))
            app.Logger.LogWarning("No admin account. Add AdminAccount:Email and AdminAccount:Password to appsettings.json.");
        else if (db.Users.Any(u => u.Email.ToLower() == email))
            app.Logger.LogWarning("AdminAccount:Email is already used by another account. Choose a different email.");
        else
        {
            db.Users.Add(new User
            {
                Name = "Administrator",
                Email = email,
                PasswordHash = MetroController.HashPassword(password),
                Role = "Admin"
            });
            db.SaveChanges();
        }
    }
}

app.Run();