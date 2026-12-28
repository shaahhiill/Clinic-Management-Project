using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Clinic.Tests;

/// <summary>Sends requests as the screens do, with choices by name. The server refuses numbers. These stand in front of .NET's own
/// methods, because C# looks in the enclosing namespace first.</summary>
internal static class Json
{
    public static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter() } };

    public static Task<HttpResponseMessage> PostAsJsonAsync<T>(this HttpClient client, string url, T body, CancellationToken ct) => client.PostAsync(url, JsonContent.Create(body, options: Options), ct);

    public static Task<HttpResponseMessage> PutAsJsonAsync<T>(this HttpClient client, string url, T body, CancellationToken ct) => client.PutAsync(url, JsonContent.Create(body, options: Options), ct);
}
