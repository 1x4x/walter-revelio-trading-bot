using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace TurtleDesk;

public sealed class IgOptions
{
    public string Mode { get; set; } = "Demo";
    public bool EnableOrders { get; set; }
    public string ApiKey { get; set; } = "";
    public string Identifier { get; set; } = "";
    public string Password { get; set; } = "";
    public string AccountId { get; set; } = "";
    public IgInstrument[] Markets { get; set; } = [];
}

public sealed record IgInstrument(string Name, string Epic, string Currency, string Expiry, decimal Size)
{
    public string? Monitor { get; init; }
}

public sealed class IgClient(HttpClient http, IgOptions options)
{
    private string? cst;
    private string? securityToken;

    private Uri Url(string path) => new(
        (options.Mode == "Live" ? "https://api.ig.com" : "https://demo-api.ig.com") + "/gateway/deal/" + path);

    public async Task LoginAsync(CancellationToken ct)
    {
        using var request = Request(HttpMethod.Post, "session", 2);
        request.Content = JsonContent.Create(new { identifier = options.Identifier, password = options.Password });
        using var response = await http.SendAsync(request, ct);
        var session = await ReadAsync(response, ct);
        if (session.Text("currentAccountId") != options.AccountId)
            throw new InvalidOperationException("The IG preferred account does not match the configured account ID.");
        var environment = session.Text("reroutingEnvironment");
        if (environment is not null && environment != options.Mode.ToUpperInvariant())
            throw new InvalidOperationException("IG returned a different environment from the selected mode.");
        cst = response.Headers.GetValues("CST").Single();
        securityToken = response.Headers.GetValues("X-SECURITY-TOKEN").Single();
    }

    public async Task<JsonElement> SendAsync(HttpMethod method, string path, int version, CancellationToken ct, object? body = null)
    {
        if (cst is null)
            await LoginAsync(ct);
        using var request = Request(method, path, version);
        request.Headers.Add("CST", cst);
        request.Headers.Add("X-SECURITY-TOKEN", securityToken);
        if (body is not null)
            request.Content = JsonContent.Create(body);
        using var response = await http.SendAsync(request, ct);
        if (response.StatusCode == HttpStatusCode.Unauthorized)
        {
            cst = null;
            securityToken = null;
        }
        // Trading requests are never retried automatically.
        return await ReadAsync(response, ct);
    }

    public async Task<Candle[]> PricesAsync(string epic, int count, DateTimeOffset now, CancellationToken ct)
    {
        var result = await SendAsync(HttpMethod.Get,
            $"prices/{Uri.EscapeDataString(epic)}?resolution=HOUR&max={count}&pageSize=0", 3, ct);
        var bars = new List<Candle>();
        foreach (var bar in result.GetProperty("prices").EnumerateArray())
        {
            if (!DateTimeOffset.TryParse(bar.Text("snapshotTimeUTC"), CultureInfo.InvariantCulture,
                    DateTimeStyles.AssumeUniversal, out var time) || time.AddHours(1) > now)
                continue;
            var open = Bid(bar, "openPrice");
            var high = Bid(bar, "highPrice");
            var low = Bid(bar, "lowPrice");
            var close = Bid(bar, "closePrice");
            if (open is null || high is null || low is null || close is null ||
                low <= 0 || low > Math.Min(open.Value, close.Value) || high < Math.Max(open.Value, close.Value))
                continue;
            bars.Add(new(time.ToUniversalTime(), open.Value, high.Value, low.Value, close.Value));
        }
        return bars.OrderBy(bar => bar.Time).ToArray();
    }

    private static decimal? Bid(JsonElement bar, string field) =>
        bar.TryGetProperty(field, out var quote) ? quote.Number("bid") : null;

    private HttpRequestMessage Request(HttpMethod method, string path, int version)
    {
        var request = new HttpRequestMessage(method, Url(path));
        request.Headers.Add("X-IG-API-KEY", options.ApiKey);
        request.Headers.Add("Version", version.ToString(CultureInfo.InvariantCulture));
        request.Headers.Accept.ParseAdd("application/json");
        return request;
    }

    private static async Task<JsonElement> ReadAsync(HttpResponseMessage response, CancellationToken ct)
    {
        if (!response.IsSuccessStatusCode)
        {
            // Avoid logging an IG response body, which can contain account data.
            throw new HttpRequestException($"IG API returned HTTP {(int)response.StatusCode}.", null, response.StatusCode);
        }
        return await response.Content.ReadFromJsonAsync<JsonElement>(cancellationToken: ct);
    }
}

internal static class IgFields
{
    public static string? Text(this JsonElement value, string field) =>
        value.ValueKind == JsonValueKind.Object && value.TryGetProperty(field, out var item) &&
        item.ValueKind == JsonValueKind.String ? item.GetString() : null;

    public static decimal? Number(this JsonElement value, string field) =>
        value.ValueKind == JsonValueKind.Object && value.TryGetProperty(field, out var item) &&
        item.ValueKind == JsonValueKind.Number && item.TryGetDecimal(out var result) ? result : null;
}
