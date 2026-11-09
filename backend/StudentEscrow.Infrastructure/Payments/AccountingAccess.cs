using Microsoft.EntityFrameworkCore;
using StudentEscrow.Application.Common;
using StudentEscrow.Application.Wallets;
using StudentEscrow.Infrastructure.Orders;
using StudentEscrow.Infrastructure.Persistence;

namespace StudentEscrow.Infrastructure.Payments;

// Roles:AccountantEmail names the one account that moves real money: it pays withdrawals and settles unmatched bank transfers.
// The Admin keeps the Arbiter role and may only look at these queues, so no single account both rules on orders and pays out.
public sealed class RoleSettings
{
    public string AccountantEmail { get; set; } = "";
}

public sealed class AccountingAccess(StudentEscrowDbContext db, RoleSettings roles, CustodialChainService custody)
{
    public async Task<bool> IsAccountantAsync(Guid userId, CancellationToken ct)
    {
        var email = roles.AccountantEmail.Trim().ToUpperInvariant();
        return email.Length > 0 && await db.Users.AsNoTracking().AnyAsync(user => user.Id == userId && user.NormalizedEmail == email, ct);
    }

    public async Task<Guid?> AccountantIdAsync(CancellationToken ct)
    {
        var email = roles.AccountantEmail.Trim().ToUpperInvariant();
        if (email.Length == 0) return null;
        return await db.Users.AsNoTracking().Where(user => user.NormalizedEmail == email).Select(user => (Guid?)user.Id).FirstOrDefaultAsync(ct);
    }

    public bool IsAccountantEmail(string? email)
    {
        var configured = roles.AccountantEmail.Trim();
        return configured.Length > 0 && string.Equals(configured, email?.Trim(), StringComparison.OrdinalIgnoreCase);
    }

    public async Task RequireAccountantAsync(Guid userId, CancellationToken ct)
    {
        if (!await IsAccountantAsync(userId, ct))
            throw new ApplicationError("ACCOUNTANT_REQUIRED", "Chỉ tài khoản Kế toán được xử lý tiền thật.", 403);
    }

    // Reading the queues and the reconciliation: the Accountant who works them, and the Admin who oversees them.
    public async Task RequireStaffAsync(Guid userId, CancellationToken ct)
    {
        if (await IsAccountantAsync(userId, ct)) return;
        await custody.RequireAdminAsync(userId, ct);
    }

    public async Task<AccountingRoleResponse> RoleAsync(Guid userId, CancellationToken ct)
    {
        var admin = false;
        try { await custody.RequireAdminAsync(userId, ct); admin = true; }
        catch (ApplicationError) { }
        return new(await IsAccountantAsync(userId, ct), admin);
    }
}
