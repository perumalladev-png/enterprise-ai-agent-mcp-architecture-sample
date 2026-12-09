using System.ComponentModel.DataAnnotations;

namespace BackendApi;

// ---------- Domain ----------
public record RecordItem(string Id, string Name, string Category, decimal UnitPrice, string Currency, int InStock);

public record WorkflowInstance(
    string Id, string Type, string RecordId, string? Note, string StartedBy, DateTimeOffset CreatedAt)
{
    public string Status { get; set; } = "Queued";
    public DateTimeOffset? CompletedAt { get; set; }
}

// ---------- RBAC ----------
public record Permission(string Name, string Description);
public record Group(string Name, string Description, List<string> Permissions);
public record User(string Username, string DisplayName, string Email, List<string> Groups);

// ---------- Request / response contracts (validated by ValidationFilter) ----------
public record TokenRequest(
    [property: Required, StringLength(50, MinimumLength = 2)] string Username);

public record TokenResponse(string AccessToken, string TokenType, int ExpiresIn, string Username,
    IReadOnlyList<string> Groups, IReadOnlyList<string> Permissions);

public record QuoteRequest(
    [property: Required, RegularExpression(@"^P-\d{3}$", ErrorMessage = "productId must look like P-100")] string ProductId,
    [property: Range(1, 1000)] int Quantity,
    [property: Range(0, 50)] decimal DiscountPercent = 0);

public record QuoteResponse(string ProductId, string ProductName, int Quantity, decimal UnitPrice,
    decimal Subtotal, decimal DiscountPercent, decimal DiscountAmount, decimal Tax, decimal Total,
    string Currency, IReadOnlyList<string> RulesApplied);

public record WorkflowRequest(
    [property: Required, AllowedValues("approval", "fulfillment")] string Type,
    [property: Required, RegularExpression(@"^P-\d{3}$")] string RecordId,
    [property: StringLength(200)] string? Note = null);
