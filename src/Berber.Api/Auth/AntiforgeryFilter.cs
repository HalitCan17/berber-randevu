using Microsoft.AspNetCore.Antiforgery;

namespace Berber.Api.Auth;

/// <summary>
/// CSRF protection for cookie-authenticated JSON endpoints. Minimal APIs only validate anti-forgery
/// tokens for form posts, so unsafe JSON requests are checked here: the request must carry the token
/// (X-XSRF-TOKEN header) that matches the anti-forgery cookie. A malicious site can make the browser
/// send our cookies, but it cannot read the token, so its forged requests fail.
/// </summary>
public sealed class AntiforgeryFilter(IAntiforgery antiforgery) : IEndpointFilter
{
    public const string HeaderName = "X-XSRF-TOKEN";

    public async ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        var http = context.HttpContext;
        var method = http.Request.Method;
        if (!(HttpMethods.IsGet(method) || HttpMethods.IsHead(method) || HttpMethods.IsOptions(method)))
        {
            try
            {
                await antiforgery.ValidateRequestAsync(http);
            }
            catch (AntiforgeryValidationException)
            {
                return TypedResults.Problem(statusCode: StatusCodes.Status400BadRequest,
                    title: "Güvenlik doğrulaması başarısız. Sayfayı yenileyip tekrar deneyin.",
                    extensions: new Dictionary<string, object?> { ["code"] = "csrf_invalid" });
            }
        }

        return await next(context);
    }
}
