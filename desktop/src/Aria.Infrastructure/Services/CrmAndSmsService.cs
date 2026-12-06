using System.Net.Http.Json;
using System.Text.Json;
using Aria.Application.Abstractions;
using Aria.Contracts.Business;
using Aria.Domain.Entities;
using Aria.Domain.Exceptions;
using Aria.Domain.Primitives;
using Aria.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Aria.Infrastructure.Services;

public sealed class KavenegarSmsSender(
    IHttpClientFactory httpClientFactory,
    ISettingsService settings,
    ISecretProtector secretProtector) : ISmsSender
{
    public async Task<(bool Success, string? ProviderId, string? Error)> SendAsync(string phone, string message, CancellationToken ct = default)
    {
        var rawKey = await settings.GetRawAsync("kavenegar_api_key", ct);
        if (string.IsNullOrWhiteSpace(rawKey))
            return (false, null, "کلید API کاوه‌نگار تنظیم نشده است.");

        string apiKey;
        try
        {
            var stored = JsonSerializer.Deserialize<string>(rawKey) ?? string.Empty;
            apiKey = stored.StartsWith("dpapi:") || stored.StartsWith("aesgcm:") ? secretProtector.Unprotect(stored) : stored;
        }
        catch
        {
            return (false, null, "خطا در رمزگشایی کلید API کاوه‌نگار.");
        }

        if (string.IsNullOrWhiteSpace(apiKey))
            return (false, null, "کلید API کاوه‌نگار خالی است.");

        try
        {
            var client = httpClientFactory.CreateClient("AriaCloud");
            var form = new Dictionary<string, string> { ["receptor"] = phone, ["message"] = message };
            var resp = await client.PostAsync($"https://api.kavenegar.com/v1/{apiKey}/sms/send.json", new FormUrlEncodedContent(form), ct);
            if (!resp.IsSuccessStatusCode)
                return (false, null, $"خطای کاوه‌نگار ({(int)resp.StatusCode})");

            return (true, Guid.NewGuid().ToString("N")[..12], null);
        }
        catch (Exception ex)
        {
            return (false, null, ex.Message);
        }
    }
}

public sealed class CrmService(
    AriaDbContext db,
    IBusinessClock clock,
    IAuditLogger auditLogger) : ICrmService
{
    public async Task<IReadOnlyList<CustomerDto>> SearchCustomersAsync(string? query, CancellationToken ct = default)
    {
        var q = db.Customers.AsNoTracking().Where(c => c.IsActive);
        if (!string.IsNullOrWhiteSpace(query))
        {
            var norm = PersianNumberNormalizer.ToLatinDigits(query).Trim();
            q = q.Where(c => c.FullName.Contains(query) || c.Phone.Contains(norm));
        }

        return await q.OrderByDescending(c => c.Id).Take(100)
            .Select(c => new CustomerDto(
                c.Id, c.FullName, c.Phone, c.BirthDate, c.NationalId, c.EconomicCode,
                c.LoyaltyTier.ToString(), c.PointsBalance, c.WalletBalance, c.CreditLimit, c.CreditBalance, c.IsActive))
            .ToListAsync(ct);
    }

    public async Task<CustomerDto> UpsertCustomerAsync(long? id, UpsertCustomerRequest req, long actorId, CancellationToken ct = default)
    {
        var phone = PersianNumberNormalizer.NormalizeIranianPhone(req.Phone);
        if (phone.Length < 10)
            throw new AriaDomainException("INVALID_PHONE", "شماره موبایل مشتری نامعتبر است.", 400);

        Customer entity;
        if (id.HasValue)
        {
            entity = await db.Customers.FirstOrDefaultAsync(c => c.Id == id.Value, ct)
                ?? throw new AriaDomainException("CUSTOMER_NOT_FOUND", "مشتری یافت نشد.", 404);
        }
        else
        {
            if (await db.Customers.AnyAsync(c => c.Phone == phone, ct))
                throw new AriaDomainException("CUSTOMER_EXISTS", "مشتری با این شماره موبایل قبلاً ثبت شده است.", 409);

            entity = new Customer { CreatedAt = clock.UtcNow };
            db.Customers.Add(entity);
        }

        entity.FullName = req.FullName.Trim();
        entity.Phone = phone;
        entity.BirthDate = req.BirthDate;
        entity.NationalId = req.NationalId;
        entity.EconomicCode = req.EconomicCode;
        entity.CreditLimit = Math.Max(0, req.CreditLimit);
        entity.Note = req.Note;
        await db.SaveChangesAsync(ct);

        return MapCustomer(entity);
    }

    public async Task<CustomerDto> SettleCreditAsync(long customerId, SettleCustomerCreditRequest req, long actorId, CancellationToken ct = default)
    {
        if (req.Amount <= 0)
            throw new AriaDomainException("INVALID_AMOUNT", "مبلغ تسویه باید بزرگ‌تر از صفر باشد.", 400);

        var customer = await db.Customers.FirstOrDefaultAsync(c => c.Id == customerId, ct)
            ?? throw new AriaDomainException("CUSTOMER_NOT_FOUND", "مشتری یافت نشد.", 404);

        customer.CreditBalance = Math.Max(0, customer.CreditBalance - req.Amount);
        db.CashBankTransactions.Add(new CashBankTransaction
        {
            TransactionDate = clock.UtcNow,
            BusinessDate = clock.GetCurrentBusinessDate(),
            AccountType = req.BankAccountId.HasValue ? LedgerAccountType.Bank : LedgerAccountType.CashRegister,
            BankAccountId = req.BankAccountId,
            Direction = LedgerDirection.In,
            Category = "CUSTOMER_SETTLEMENT",
            Amount = req.Amount,
            ReferenceType = "Customer",
            ReferenceId = customer.Id,
            Description = req.Note ?? $"تسویه بدهی مشتری {customer.FullName}",
            CreatedBy = actorId
        });

        await db.SaveChangesAsync(ct);
        await auditLogger.LogAsync("CUSTOMER_CREDIT_SETTLED", "Customer", customer.Id.ToString(),
            after: new { req.Amount, remaining = customer.CreditBalance }, userId: actorId, ct: ct);

        return MapCustomer(customer);
    }

    public async Task<CouponDto> CreateCouponAsync(CreateCouponRequest req, long actorId, CancellationToken ct = default)
    {
        var code = req.Code.Trim().ToUpperInvariant();
        if (await db.Coupons.AnyAsync(c => c.Code == code, ct))
            throw new AriaDomainException("COUPON_EXISTS", "این کد تخفیف قبلاً ثبت شده است.", 409);

        var entity = new Coupon
        {
            Code = code,
            Type = Enum.TryParse<CouponType>(req.Type, true, out var t) ? t : CouponType.Percent,
            Value = req.Value,
            MinOrderAmount = req.MinOrderAmount,
            MaxDiscountAmount = req.MaxDiscountAmount,
            UsageLimit = req.UsageLimit,
            ValidTo = req.ValidTo,
            IsActive = true
        };
        db.Coupons.Add(entity);
        await db.SaveChangesAsync(ct);

        return new CouponDto(entity.Id, entity.Code, entity.Type.ToString(), entity.Value, entity.MinOrderAmount, entity.MaxDiscountAmount, entity.UsageLimit, entity.UsageCount, entity.IsActive);
    }

    public async Task<IReadOnlyList<CouponDto>> GetCouponsAsync(CancellationToken ct = default) =>
        await db.Coupons.AsNoTracking().OrderByDescending(c => c.Id)
            .Select(c => new CouponDto(c.Id, c.Code, c.Type.ToString(), c.Value, c.MinOrderAmount, c.MaxDiscountAmount, c.UsageLimit, c.UsageCount, c.IsActive))
            .ToListAsync(ct);

    public async Task<GiftCardDto> CreateGiftCardAsync(CreateGiftCardRequest req, long actorId, CancellationToken ct = default)
    {
        var code = req.Code.Trim().ToUpperInvariant();
        var entity = new GiftCard
        {
            Code = code,
            InitialBalance = req.InitialBalance,
            CurrentBalance = req.InitialBalance,
            CustomerId = req.CustomerId,
            ExpiresAt = req.ExpiresAt,
            Status = GiftCardStatus.Active
        };
        db.GiftCards.Add(entity);
        await db.SaveChangesAsync(ct);

        return new GiftCardDto(entity.Id, entity.Code, entity.InitialBalance, entity.CurrentBalance, entity.Status.ToString(), entity.ExpiresAt);
    }

    public async Task<SmsDeliveryDto> QueueSmsAsync(SendSmsRequest req, CancellationToken ct = default)
    {
        var delivery = new SmsDelivery
        {
            RecipientPhone = PersianNumberNormalizer.NormalizeIranianPhone(req.Phone),
            TemplateOrEvent = req.EventName,
            MessageText = req.Message,
            Status = SmsStatus.Pending,
            CreatedAt = clock.UtcNow
        };
        db.SmsDeliveries.Add(delivery);
        await db.SaveChangesAsync(ct);

        return new SmsDeliveryDto(delivery.Id, delivery.RecipientPhone, delivery.TemplateOrEvent, delivery.Status.ToString(), delivery.ErrorMessage, delivery.CreatedAt);
    }

    private static CustomerDto MapCustomer(Customer c) =>
        new(c.Id, c.FullName, c.Phone, c.BirthDate, c.NationalId, c.EconomicCode,
            c.LoyaltyTier.ToString(), c.PointsBalance, c.WalletBalance, c.CreditLimit, c.CreditBalance, c.IsActive);
}
