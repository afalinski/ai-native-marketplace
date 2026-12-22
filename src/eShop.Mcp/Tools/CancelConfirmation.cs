using System.Collections.Concurrent;
using System.Security.Claims;
using System.Text.Json;

using Microsoft.AspNetCore.DataProtection;

namespace eShop.Mcp.Tools;

// Who was asked: the user and the OAuth client. Only that pair may answer.
public sealed record CancelCaller(string Sub, string ClientId)
{
    public static CancelCaller? From(ClaimsPrincipal? user)
    {
        var sub = user?.FindFirst("sub")?.Value;
        // Identity.API puts "client_id" in its access tokens; other authorization servers use "azp".
        var clientId = user?.FindFirst("client_id")?.Value ?? user?.FindFirst("azp")?.Value;
        return string.IsNullOrEmpty(sub) || string.IsNullOrEmpty(clientId) ? null : new CancelCaller(sub, clientId);
    }
}

// Binds a confirmation answer to the question that was asked and to the caller who was asked. The question travels in
// requestState as a signed, encrypted, time-limited payload, and each state is accepted once. The used ids are kept in
// memory until they expire, which is enough for the single instance this server runs as.
public sealed class CancelConfirmation
{
    private static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(5);

    private readonly ITimeLimitedDataProtector _protector;
    private readonly ConcurrentDictionary<Guid, DateTimeOffset> _used = new();

    public CancelConfirmation(IDataProtectionProvider provider)
    {
        _protector = provider.CreateProtector("eShop.Mcp.CancelOrder.v2").ToTimeLimitedDataProtector();
    }

    // reaskedFrom is set when this is a second question, asked because the status changed from that one.
    public string Protect(int orderId, string reason, string statusAtAsk, CancelCaller caller, string? reaskedFrom = null)
    {
        var payload = new Payload(Guid.NewGuid(), orderId, reason, statusAtAsk, caller.Sub, caller.ClientId,
            Reasked: reaskedFrom is not null, ReaskedFrom: reaskedFrom);
        return _protector.Protect(JsonSerializer.Serialize(payload), Lifetime);
    }

    // True only the first time, and only when the state was made for this order, reason and caller.
    public bool TryRedeem(string? state, int orderId, string reason, CancelCaller caller, out AskedQuestion asked)
    {
        asked = default;
        if (string.IsNullOrEmpty(state))
        {
            return false;
        }

        Payload? payload;
        DateTimeOffset expires;
        try
        {
            payload = JsonSerializer.Deserialize<Payload>(_protector.Unprotect(state, out expires));
        }
        catch (Exception ex) when (ex is System.Security.Cryptography.CryptographicException or JsonException)
        {
            return false;
        }

        if (payload is null || payload.OrderId != orderId || payload.Reason != reason
            || payload.Sub != caller.Sub || payload.ClientId != caller.ClientId)
        {
            return false;
        }

        // An expired state is refused above, so its id does not have to be remembered any longer.
        var now = DateTimeOffset.UtcNow;
        foreach (var (id, expiry) in _used)
        {
            if (expiry < now)
            {
                _used.TryRemove(id, out _);
            }
        }

        if (!_used.TryAdd(payload.Id, expires))
        {
            return false;
        }

        asked = new AskedQuestion(payload.StatusAtAsk, payload.Reasked ? payload.ReaskedFrom : null);
        return true;
    }

    private sealed record Payload(Guid Id, int OrderId, string Reason, string StatusAtAsk, string Sub, string ClientId,
        bool Reasked, string? ReaskedFrom);
}

// What the redeemed state says about the question: the status it showed and, for a second question, the status before.
public readonly record struct AskedQuestion(string Status, string? ReaskedFrom);
