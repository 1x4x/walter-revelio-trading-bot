using System.Text.Json;
using System.Threading.Channels;

namespace TurtleDesk;

public sealed record IgView(string Mode, string Status, DateTimeOffset? Updated, Market[] Markets);
public sealed record IgJournal(DateTimeOffset LastEntryBar, string? Pending, string? DealId);
public sealed record IgCache(DateTimeOffset Hour, Market[] Markets);

public sealed class IgTrading(
    IConfiguration config,
    IWebHostEnvironment host,
    IHttpClientFactory clients,
    ILogger<IgTrading> log) : BackgroundService
{
    private IgOptions options = config.GetSection("Ig").Get<IgOptions>() ?? new();
    private readonly bool configuredOrders = config.GetValue<bool>("Ig:EnableOrders");
    private readonly Channel<IgProfile> switches = Channel.CreateBounded<IgProfile>(
        new BoundedChannelOptions(1) { SingleReader = true, FullMode = BoundedChannelFullMode.DropOldest });
    private readonly string directory = Path.Combine(host.ContentRootPath, "Data");
    private IgView view = new("Demo", "IG is unconfigured", null, []);
    public IgView View => Volatile.Read(ref view);
    public string? ActiveProfileName { get; private set; }
    public bool CanSwitchProfiles => !configuredOrders;

    public bool ActivateProfile(IgProfile profile)
    {
        return CanSwitchProfiles && !profile.Options.EnableOrders && switches.Writer.TryWrite(profile);
    }
    public string Label(string epic) => options.Markets.FirstOrDefault(m => m.Epic == epic)?.Name ?? epic;

    public string? MonitorEpic(MarketMonitor monitor) =>
        options.Markets.FirstOrDefault(m =>
            m.Monitor is { Length: > 0 }
                ? string.Equals(m.Monitor, monitor.Slug, StringComparison.OrdinalIgnoreCase)
                : string.Equals(m.Name, monitor.Name, StringComparison.OrdinalIgnoreCase))?.Epic;

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            using var account = CancellationTokenSource.CreateLinkedTokenSource(ct);
            var running = RunAccountSafelyAsync(options, account.Token);
            IgProfile selected;
            try { selected = await switches.Reader.ReadAsync(ct); }
            finally
            {
                await account.CancelAsync();
                await running;
            }
            Volatile.Write(ref options, selected.Options);
            ActiveProfileName = selected.Name;
            Volatile.Write(ref view, new(selected.Options.Mode, "Switching IG account", null, []));
        }
    }

    private async Task RunAccountSafelyAsync(IgOptions options, CancellationToken ct)
    {
        try { await RunAccountAsync(options, ct); }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            log.LogWarning("IG account data unavailable: {ErrorType}", ex.GetType().Name);
            Volatile.Write(ref view, new(options.Mode, "IG account data could not be opened", null, []));
        }
    }

    private async Task RunAccountAsync(IgOptions options, CancellationToken ct)
    {
        void Status(string status) => Volatile.Write(ref view, View with { Mode = options.Mode, Status = status });

        if (string.IsNullOrWhiteSpace(options.ApiKey))
            return;

        if (options.Mode is not ("Demo" or "Live") ||
            string.IsNullOrWhiteSpace(options.AccountId) || string.IsNullOrWhiteSpace(options.Identifier) ||
            string.IsNullOrWhiteSpace(options.Password) ||
            options.Markets.Length != 5 ||
            options.Markets.Select(m => m.Epic).Distinct(StringComparer.OrdinalIgnoreCase).Count() != 5 ||
            options.Markets.Any(m => string.IsNullOrWhiteSpace(m.Epic) || string.IsNullOrWhiteSpace(m.Name) ||
                options.EnableOrders && (m.Size <= 0 || m.Currency.Length != 3 || string.IsNullOrWhiteSpace(m.Expiry))))
        {
            Status("Check the IG account and five market settings");
            return;
        }

        Directory.CreateDirectory(directory);
        string accountKey = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
            System.Text.Encoding.UTF8.GetBytes(options.AccountId)))[..16];
        string prefix = Path.Combine(directory, $"ig-{options.Mode.ToLowerInvariant()}-{accountKey}");
        // A single instance owns the account journal and the right to submit orders.
        await using var accountLock = TryLock(prefix + ".lock");
        if (accountLock is null)
        {
            Status("Another bot instance owns this IG account");
            return;
        }

        var client = new IgClient(clients.CreateClient("IG"), options);
        var journal = await ReadAsync<IgJournal>(prefix + "-orders.json", ct) ?? new(default, null, null);
        var cache = await ReadAsync<IgCache>(prefix + "-candles.json", ct) ?? new(default, []);
        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(1));

        do
        {
            try
            {
                var now = DateTimeOffset.UtcNow;
                var hour = new DateTimeOffset(now.Year, now.Month, now.Day, now.Hour, 0, 0, TimeSpan.Zero);
                if (cache.Hour < hour && now.Minute >= 1)
                {
                    var refreshed = new List<Market>();
                    foreach (var instrument in options.Markets)
                    {
                        var old = cache.Markets.FirstOrDefault(m => m.Symbol == instrument.Epic);
                        int count = old is null ? 1200 : Math.Clamp((int)(hour - cache.Hour).TotalHours + 1, 2, 1200);
                        Candle[] candles;
                        try
                        {
                            candles = await client.PricesAsync(instrument.Epic, count, now, ct);
                        }
                        catch (HttpRequestException ex) when (ex.StatusCode is System.Net.HttpStatusCode.NotFound or System.Net.HttpStatusCode.BadRequest)
                        {
                            // An unavailable instrument should not prevent the other market pages refreshing.
                            log.LogWarning("IG candles unavailable for {Epic}: {StatusCode}", instrument.Epic, ex.StatusCode);
                            if (old is not null)
                                refreshed.Add(old);
                            continue;
                        }
                        var merged = candles.Concat(old?.Candles ?? []).DistinctBy(c => c.Time)
                            .OrderBy(c => c.Time).TakeLast(1600).ToArray();
                        if (merged.Length >= 21)
                            refreshed.Add(new(instrument.Epic, false, merged));
                    }
                    var next = new IgCache(hour, refreshed.ToArray());
                    await WriteAsync(prefix + "-candles.json", next, ct);
                    cache = next;
                }

                Volatile.Write(ref view, new(options.Mode, options.EnableOrders ? "Monitoring for signals" : "Quotes only",
                    cache.Hour == default ? null : cache.Hour, cache.Markets));
                if (!options.EnableOrders || cache.Hour != hour)
                    continue;

                var positions = (await client.SendAsync(HttpMethod.Get, "positions", 2, ct)).GetProperty("positions");

                if (journal.Pending is string reference)
                {
                    var confirmation = await client.SendAsync(HttpMethod.Get, $"confirms/{reference}", 1, ct);
                    string? status = confirmation.Text("dealStatus");
                    if (status is not ("ACCEPTED" or "REJECTED"))
                        continue;
                    if (status == "ACCEPTED" && confirmation.Text("dealId") is not { Length: > 0 })
                        continue;

                    var resolved = journal with { Pending = null, DealId = status == "ACCEPTED" ? confirmation.Text("dealId") : null };
                    await WriteAsync(prefix + "-orders.json", resolved, ct);
                    journal = resolved;
                    Status(status == "ACCEPTED" ? "IG confirmed the long entry" : "IG rejected the entry");
                    continue;
                }

                if (journal.DealId is string dealId)
                {
                    var own = positions.EnumerateArray().FirstOrDefault(p => p.GetProperty("position").Text("dealId") == dealId);
                    if (own.ValueKind == JsonValueKind.Undefined)
                    {
                        // Allow the confirmation and the positions view to converge before clearing a newly filled deal.
                        if (now - journal.LastEntryBar < TimeSpan.FromHours(2))
                            continue;
                        var closed = journal with { DealId = null, LastEntryBar = hour.AddHours(-1) };
                        await WriteAsync(prefix + "-orders.json", closed, ct);
                        journal = closed;
                        continue;
                    }
                    await ManageStopAsync(client, own, cache, ct);
                    Status("Long position open");
                    continue;
                }

                if (positions.GetArrayLength() > 0)
                {
                    Status("An existing account position blocks new entries");
                    continue;
                }

                if (journal.LastEntryBar >= hour.AddHours(-1) || now.Minute > 5)
                    continue;

                foreach (var instrument in options.Markets)
                {
                    var market = cache.Markets.FirstOrDefault(m => m.Symbol == instrument.Epic);
                    if (market is null || market.Candles[^1].Time != hour.AddHours(-1))
                        continue;
                    var setup = LastSetup(market);
                    if (!setup.Confirmed(market.Candles[^1]) || market.Candles[^2].Close > setup.Breakout)
                        continue;

                    var working = await client.SendAsync(HttpMethod.Get, "workingorders", 2, ct);
                    if (working.GetProperty("workingOrders").GetArrayLength() > 0)
                    {
                        Status("An existing IG working order blocks new entries");
                        break;
                    }
                    var quote = (await client.SendAsync(HttpMethod.Get, MarketPath(instrument.Epic), 2, ct)).GetProperty("snapshot");
                    if (quote.Text("marketStatus") != "TRADEABLE" ||
                        quote.Number("offer") is not decimal offer || quote.Number("bid") is not decimal bid ||
                        quote.Number("delayTime") != 0 ||
                        bid <= setup.Breakout || offer < bid || offer - bid > setup.Atr / 10 ||
                        offer - market.Candles[^1].Close > setup.Atr / 2)
                        continue;

                    decimal stop = Math.Max(offer - 2 * setup.Atr, setup.Trail ?? 0);
                    if (quote.Number("decimalPlacesFactor") is decimal places && places is >= 0 and <= 12)
                        stop = decimal.Round(stop, (int)places, MidpointRounding.ToNegativeInfinity);
                    if (stop <= 0 || stop >= bid)
                        continue;

                    string dealReference = "td-" + Guid.NewGuid().ToString("N")[..24];
                    var pending = new IgJournal(market.Candles[^1].Time, dealReference, null);
                    await WriteAsync(prefix + "-orders.json", pending, ct);
                    journal = pending;
                    await client.SendAsync(HttpMethod.Post, "positions/otc", 2, ct, new
                    {
                        epic = instrument.Epic, expiry = instrument.Expiry, currencyCode = instrument.Currency,
                        size = instrument.Size, dealReference, direction = "BUY", orderType = "MARKET",
                        timeInForce = "FILL_OR_KILL", forceOpen = true, guaranteedStop = false,
                        trailingStop = false, stopLevel = stop
                    });
                    Status("Entry submitted to IG; awaiting confirmation");
                    break;
                }
            }
            catch (Exception ex) when (ex is HttpRequestException or JsonException or IOException or
                                        InvalidOperationException or KeyNotFoundException or TimeoutException ||
                                        ex is TaskCanceledException && !ct.IsCancellationRequested)
            {
                Status(journal.Pending is null ? "IG refresh failed; retrying" : "Order confirmation unresolved; new entries paused");
                log.LogWarning("IG worker: {ErrorType} {StatusCode}", ex.GetType().Name, (ex as HttpRequestException)?.StatusCode);
            }
        }
        while (await timer.WaitForNextTickAsync(ct));
    }

    private static async Task ManageStopAsync(IgClient client, JsonElement own, IgCache cache, CancellationToken ct)
    {
        var position = own.GetProperty("position");
        var marketData = own.GetProperty("market");
        string? epic = marketData.Text("epic");
        var market = cache.Markets.FirstOrDefault(m => m.Symbol == epic);
        if (market is null || position.Text("direction") != "BUY" || position.Text("dealId") is not string dealId ||
            marketData.Text("marketStatus") != "TRADEABLE" || position.Number("stopLevel") is not decimal existing ||
            LastSetup(market).Trail is not decimal trail || trail <= existing || marketData.Number("bid") is not decimal bid)
            return;
        if (bid <= trail && position.Number("size") is decimal size && size > 0)
        {
            // The close names the existing deal, so it cannot open a short or close another position.
            await client.SendAsync(HttpMethod.Delete, "positions/otc", 1, ct, new
            {
                dealId, size, direction = "SELL", orderType = "MARKET", timeInForce = "FILL_OR_KILL"
            });
            return;
        }
        await client.SendAsync(HttpMethod.Put, $"positions/otc/{Uri.EscapeDataString(dealId)}", 2, ct,
            new { stopLevel = trail, guaranteedStop = false, trailingStop = false });
    }

    private static TurtleSetup LastSetup(Market market)
    {
        var sessions = new TurtleSessions(false);
        return market.Candles.Select(sessions.Add).Last();
    }

    private static string MarketPath(string epic) => $"markets/{Uri.EscapeDataString(epic)}";

    private static FileStream? TryLock(string path)
    {
        try { return new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None); }
        catch (IOException) { return null; }
    }

    private static async Task<T?> ReadAsync<T>(string path, CancellationToken ct)
    {
        if (!File.Exists(path))
            return default;
        await using var stream = File.OpenRead(path);
        return await JsonSerializer.DeserializeAsync<T>(stream, cancellationToken: ct);
    }

    private static async Task WriteAsync<T>(string path, T data, CancellationToken ct)
    {
        string temporary = path + ".tmp";
        await using (var stream = File.Create(temporary))
        {
            await JsonSerializer.SerializeAsync(stream, data, cancellationToken: ct);
            stream.Flush(flushToDisk: true);
        }
        File.Move(temporary, path, overwrite: true);
    }
}
