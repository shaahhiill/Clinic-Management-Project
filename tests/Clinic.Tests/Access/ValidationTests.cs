using System.ComponentModel.DataAnnotations;
using Clinic.Tests.Support;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Validation;

namespace Clinic.Tests.Access;

public sealed class ValidationTests(ClinicApp app) : IClassFixture<ClinicApp>
{
    /// <summary>.NET generates the checks at build time and says nothing about types it misses, such as those used only inside an array.</summary>
    [Fact]
    public void Every_request_type_with_rules_is_really_checked()
    {
        var options = app.Services.GetRequiredService<IOptions<ValidationOptions>>().Value;
        var withRules = typeof(Program).Assembly.GetTypes().Where(t => t.IsPublic && t.Namespace?.StartsWith("Clinic.Web.Features", StringComparison.Ordinal) is true
            && t.GetProperties().Any(p => p.IsDefined(typeof(ValidationAttribute), true))).ToList();
        Assert.True(withRules.Count > 20);
#pragma warning disable ASP0029 // Experimental, and used only here.
        Assert.Empty(withRules.Where(t => !options.TryGetValidatableTypeInfo(t, out _)).Select(t => t.Name));
#pragma warning restore ASP0029
    }
}
