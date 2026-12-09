using System.ComponentModel.DataAnnotations;
using System.IdentityModel.Tokens.Jwt;

namespace BackendApi.Security;

public static class EndpointExtensions
{
    /// <summary>Requires a valid JWT AND the given RBAC permission. Every decision is audit-logged.</summary>
    public static RouteHandlerBuilder RequirePermission(this RouteHandlerBuilder builder, string permission) =>
        builder
            .RequireAuthorization()
            .AddEndpointFilter(async (ctx, next) =>
            {
                var http = ctx.HttpContext;
                var rbac = http.RequestServices.GetRequiredService<RbacService>();
                var log = http.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger("Audit");
                var username = http.User.FindFirst(JwtRegisteredClaimNames.Sub)?.Value ?? "anonymous";

                var allowed = rbac.HasPermission(username, permission);
                log.LogInformation("AUDIT user={User} permission={Permission} path={Path} allowed={Allowed}",
                    username, permission, http.Request.Path, allowed);

                if (!allowed)
                    return Results.Problem(statusCode: StatusCodes.Status403Forbidden, title: "Forbidden",
                        detail: $"User '{username}' is missing permission '{permission}'.");

                return await next(ctx);
            })
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden);

    /// <summary>Validates the request body using its DataAnnotations (schema validation).</summary>
    public static RouteHandlerBuilder Validate<T>(this RouteHandlerBuilder builder) where T : class =>
        builder
            .AddEndpointFilter(async (ctx, next) =>
            {
                var body = ctx.Arguments.OfType<T>().FirstOrDefault();
                if (body is null)
                    return Results.ValidationProblem(new Dictionary<string, string[]> { ["body"] = ["Request body is required."] });

                var results = new List<ValidationResult>();
                if (!Validator.TryValidateObject(body, new ValidationContext(body), results, validateAllProperties: true))
                {
                    var errors = results
                        .GroupBy(r => r.MemberNames.FirstOrDefault() ?? "body")
                        .ToDictionary(g => g.Key, g => g.Select(r => r.ErrorMessage ?? "invalid").ToArray());
                    return Results.ValidationProblem(errors);
                }
                return await next(ctx);
            })
            .ProducesValidationProblem();
}
