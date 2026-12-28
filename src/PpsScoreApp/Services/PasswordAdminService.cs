using System.Data;
using System.Security.Claims;
using System.Security.Cryptography;
using ClosedXML.Excel;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.EntityFrameworkCore;
using PpsScoreApp.Data;
using PpsScoreApp.Domain;

namespace PpsScoreApp.Services;

public sealed class PasswordAdminService(IDbContextFactory<AppDbContext> factory,
    AuthenticationStateProvider auth, AuditLogger audit, ILogger<PasswordAdminService> logger)
{
    public sealed class PendingChange
    {
        internal PendingChange(int adminId, bool bulk) => (AdminId, Bulk) = (adminId, bulk);
        internal int AdminId { get; }
        internal bool Bulk { get; }
        internal readonly Dictionary<int, Change> Changes = new();
        public int Count => Changes.Count;
    }

    internal sealed record Change(string Login, int? TeacherId, bool IsAdmin, bool IsReviewer,
        bool Active, string OldHash, string NewHash);

    private async Task<AppUser> RequireAdminAsync(AppDbContext db)
    {
        var principal = (await auth.GetAuthenticationStateAsync()).User;
        if (principal.Identity?.IsAuthenticated == true && principal.IsInRole("Admin")
            && int.TryParse(principal.FindFirstValue(ClaimTypes.NameIdentifier), out int id))
        {
            var admin = await db.Users.AsNoTracking().SingleOrDefaultAsync(u =>
                u.Id == id && u.Login == principal.Identity.Name && u.IsActive && u.IsAdmin);
            if (admin != null) return admin;
        }
        throw new UnauthorizedAccessException();
    }

    private static string Generate(PendingChange plan, AppUser user)
    {
        const string alphabet = "ABCDEFGHJKLMNPQRSTUVWXYZabcdefghijkmnopqrstuvwxyz23456789";
        var password = RandomNumberGenerator.GetString(alphabet, 16);
        plan.Changes.Add(user.Id, new Change(user.Login, user.TeacherId, user.IsAdmin, user.IsReviewer,
            user.IsActive, user.PasswordHash, PasswordHasher.Hash(password)));
        return password;
    }

    public async Task<(string Password, PendingChange Plan)> PrepareAsync(int userId)
    {
        await using var db = await factory.CreateDbContextAsync();
        var admin = await RequireAdminAsync(db);
        var user = await db.Users.AsNoTracking().SingleAsync(u => u.Id == userId);
        var plan = new PendingChange(admin.Id, bulk: false);
        return (Generate(plan, user), plan);
    }

    public async Task<(byte[] File, PendingChange? Plan)> ExportAsync(bool generatePasswords)
    {
        await using var db = await factory.CreateDbContextAsync();
        var admin = await RequireAdminAsync(db);
        var rows = await (from t in db.Teachers.AsNoTracking()
                          join account in db.Users.AsNoTracking().Where(u => !u.IsAdmin)
                              on t.Id equals account.TeacherId into accounts
                          from u in accounts.DefaultIfEmpty()
                          orderby t.Department!.Name, t.FullName, t.Id
                          select new { Department = t.Department!.Name, t.FullName, User = u })
                         .ToListAsync();

        var plan = generatePasswords ? new PendingChange(admin.Id, bulk: true) : null;
        using var book = new XLWorkbook();
        var sheet = book.Worksheets.Add("Преподаватели");
        string[] columns = ["Кафедра", "Преподаватель", "Логин", "Статус", "Новый пароль"];
        int lastColumn = generatePasswords ? 5 : 4;
        for (int c = 1; c <= lastColumn; c++)
            sheet.Cell(1, c).Value = columns[c - 1];

        int r = 1;
        foreach (var row in rows)
        {
            r++;
            sheet.Cell(r, 1).Value = row.Department;
            sheet.Cell(r, 2).Value = row.FullName;
            sheet.Cell(r, 3).Value = row.User?.Login;
            sheet.Cell(r, 4).Value = row.User == null ? "Нет учётной записи"
                : row.User.IsActive ? "Активна" : "Отключена";
            if (plan != null && row.User != null)
                sheet.Cell(r, 5).Value = Generate(plan, row.User);
        }

        sheet.Row(1).Style.Font.Bold = true;
        sheet.Row(1).Height = 22;
        sheet.SheetView.FreezeRows(1);
        sheet.Range(1, 1, r, lastColumn).SetAutoFilter();
        sheet.Column(1).Width = 52;
        sheet.Column(2).Width = 36;
        sheet.Column(3).Width = 25;
        sheet.Column(4).Width = 24;
        if (generatePasswords)
        {
            sheet.Column(5).Width = 26;
            sheet.Column(5).Style.Font.FontName = "Consolas";
        }
        if (r > 1) sheet.Range(2, 1, r, lastColumn).Style.Alignment.WrapText = true;
        using var stream = new MemoryStream();
        book.SaveAs(stream);
        audit.Log(admin.Login, plan == null ? "Выгрузка логинов преподавателей"
            : $"Подготовлен Excel с новыми паролями без активации ({plan.Count})");
        return (stream.ToArray(), plan);
    }

    // Между скачиванием и подтверждением другой администратор мог изменить доступ.
    // Сверяем весь набор и записываем только хеши, одной транзакцией.
    public async Task<bool> ApplyAsync(PendingChange plan)
    {
        await using var db = await factory.CreateDbContextAsync();
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable);
        var admin = await RequireAdminAsync(db);
        if (plan.AdminId != admin.Id || plan.Count == 0) return false;

        var users = plan.Bulk
            ? await db.Users.Where(u => !u.IsAdmin && u.TeacherId != null).ToListAsync()
            : await db.Users.Where(u => u.Id == plan.Changes.Keys.Single()).ToListAsync();
        if (users.Count != plan.Count) return false;
        foreach (var user in users)
        {
            if (!plan.Changes.TryGetValue(user.Id, out var change)
                || user.Login != change.Login || user.TeacherId != change.TeacherId
                || user.IsAdmin != change.IsAdmin || user.IsReviewer != change.IsReviewer
                || user.IsActive != change.Active || user.PasswordHash != change.OldHash)
                return false;
            user.PasswordHash = change.NewHash;
        }
        await db.SaveChangesAsync();
        await tx.CommitAsync();
        try
        {
            audit.Log(admin.Login, plan.Bulk ? $"Изменены пароли преподавателей ({users.Count})"
                : $"Изменён пароль пользователя «{users.Single().Login}»");
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Не удалось записать смену паролей в журнал");
        }
        return true;
    }
}
