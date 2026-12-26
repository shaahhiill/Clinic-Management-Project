namespace Clinic.Web.Features;

public static class Input
{
    /// <summary>Trims, and treats blank as not given.</summary>
    public static string? Clean(this string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();

    /// <summary>One field error in the same shape as automatic validation.</summary>
    public static Microsoft.AspNetCore.Http.HttpResults.ValidationProblem Invalid(string field, string message) =>
        TypedResults.ValidationProblem(new Dictionary<string, string[]> { [field] = [message] });
}
