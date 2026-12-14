<p align="center">
  <img src="docs/images/turtle-desk.svg" width="72" height="72" alt="Turtle Desk icon">
</p>

<h1 align="center">Walter Revelio Trading Bot</h1>

<p align="center">A dark-mode Blazor workspace for replaying Turtle Breakout trades.</p>

<p align="center"><strong>C# · .NET 10 · Blazor Server · JSON storage</strong></p>

## 📈 Dashboard

![Turtle Desk dashboard with candlesticks, breakout levels, and color-coded trade markers](docs/images/dashboard.png)

Turtle Desk applies Revelio Trading’s published breakout rules to historical candles. The chart plots the breakout level, the 10-session low, the active stop, and simulated trades. Sell markers show the result in SEK and as a percentage. Change **Simulated position (SEK)** to recalculate the monetary result and update the position size in the ledger. [Revelio Trading’s strategy walkthrough](https://www.youtube.com/watch?v=H_w4c63UF2c)

| Chart marker | Meaning |
| --- | --- |
| 🔵 Blue | Buy |
| 🟢 Green | Sell at a profit |
| 🔴 Red | Sell at a loss |
| ⚪ Gray | Break-even sell |

## 🧾 Trade ledger

![Trade ledger showing entry and exit prices, losing and winning returns, and stop reasons](docs/images/trade-ledger.png)

The replay permits **one open long position at a time**. The ledger records entry and exit times, prices, per-trade return, and exit reason. An open trade stays open at the end of the dataset.

## 🚀 Run locally

Install the .NET 10 SDK, then run the following from the checkout. The repository's SDK configuration selects an installed .NET 10 feature band.

```bash
git clone https://github.com/1x4x/walter-revelio-trading-bot.git
cd walter-revelio-trading-bot
dotnet run --launch-profile http
```

Open [localhost:5003](http://localhost:5003). The first launch seeds a synthetic demo. **Import JSON** and **Load demo** replace the active dataset in `Data/market.json`. The app recomputes trades from that file when it loads.

## 📂 Import candle data

Include 21–100,000 candles in a file up to 16 MB. Use `daily: true` for one candle per UTC date. For intraday data, set `daily: false`, use candle opening timestamps with explicit UTC offsets, and keep each candle within a 17:00 New York trading session. The snippet shows the structure of one candle.

```json
{
  "symbol": "EXAMPLE",
  "daily": true,
  "candles": [
    {"time": "2025-01-01T00:00:00Z", "open": 100, "high": 103, "low": 99, "close": 102}
  ]
}
```

## ⚙️ Replay rules

1. **Entry.** Buy when price exceeds the high of the previous 20 completed sessions. If the candle opens above that level, use the opening price.
2. **Exit.** Sell at the higher of the fixed stop two Wilder ATR(20) below entry and the low of the previous 10 completed sessions. A gap through an active stop fills at the open.
3. **Intrabar order.** If the entry candle also touches the stop, the replay assumes the entry happened first. It permits one entry per candle.

Returns exclude fees and slippage. This local app simulates historical fills. Exact signal parity with TradingView remains unverified.


## 🔌 IG Markets automation

For local account switching, open **IG Accounts** at [localhost:5003/admin](http://localhost:5003/admin). Choose a vault passphrase, save a named Demo or Live profile with its five instrument EPICs, and select **Use for market data**. Profiles persist in the encrypted file `Data/ig-profiles.vault`. Unlock the vault and select a profile again after restarting. The admin page switches market data only. The server configuration below controls order submission.

**Demo** routes orders to IG's paper-trading account. The app starts with order submission disabled. To connect, create an IG API key and configure your preferred IG account. Keep credentials in .NET user secrets or environment variables.

```powershell
dotnet user-secrets set "Ig:ApiKey" "<DEMO_API_KEY>"
dotnet user-secrets set "Ig:Identifier" "<IG_USERNAME>"
dotnet user-secrets set "Ig:Password" "<IG_PASSWORD>"
dotnet user-secrets set "Ig:AccountId" "<DEMO_ACCOUNT_ID>"
```

Add the following section to your local `appsettings.Development.json` or set the corresponding `Ig__...` environment variables. Replace each placeholder with an EPIC from your own IG account. Supply the actual expiry and dealing currency and set `Size` in IG dealing units for each instrument before enabling orders.

```json
"Ig": {
  "Mode": "Demo",
  "EnableOrders": false,
  "Markets": [
    {"Name":"S&P 500","Epic":"YOUR_US500_EPIC","Currency":"USD","Expiry":"-","Size":0},
    {"Name":"Nasdaq","Epic":"YOUR_US_TECH_EPIC","Currency":"USD","Expiry":"-","Size":0},
    {"Name":"Gold","Epic":"YOUR_GOLD_EPIC","Currency":"USD","Expiry":"-","Size":0},
    {"Name":"Silver","Epic":"YOUR_SILVER_EPIC","Currency":"USD","Expiry":"-","Size":0},
    {"Name":"Bitcoin","Epic":"YOUR_BITCOIN_EPIC","Currency":"USD","Expiry":"-","Size":0}
  ]
}
```

Run the app and choose an IG instrument under **Chart source**. Its completed hourly candles load automatically after each hour closes. The chart and ledger show the replay for the selected instrument. Order submissions and pending confirmations are tracked separately in account-specific JSON files under `Data/`.

## 🖥️ Multi-monitor workspace

Open a market from the dashboard navigation to create a new tab. Move each tab into its own window and drag it to the monitor you want. Each page stays on its market, defaults to the confirmed breakout replay, and refreshes its chart and ledger when the shared IG worker publishes completed hourly candles. Each window can use its own candle range and simulated SEK position size.

| Market | Local monitor | Screenshot |
| --- | --- | --- |
| 📊 S&P 500 | [Open S&P 500](http://localhost:5003/markets/sp500) | [View chart and ledger](docs/images/sp500.png) |
| 💻 Nasdaq | [Open Nasdaq](http://localhost:5003/markets/nasdaq) | [View chart and ledger](docs/images/nasdaq.png) |
| 🟡 Gold | [Open Gold](http://localhost:5003/markets/gold) | [View chart and ledger](docs/images/gold.png) |
| ⚪ Silver | [Open Silver](http://localhost:5003/markets/silver) | [View chart and ledger](docs/images/silver.png) |
| ₿ Bitcoin | [Open Bitcoin](http://localhost:5003/markets/bitcoin) | [View chart and ledger](docs/images/bitcoin.png) |

The five market names in the sample configuration map to these pages automatically. If you use custom display names, add a `Monitor` field to each market with its URL slug (`sp500`, `nasdaq`, `gold`, `silver`, or `bitcoin`). A monitor displays a waiting message until its configured IG candles arrive. The five pages share one connection and one trading worker.

### 📷 Screenshots

The dashboard and all five monitor screenshots were captured from the running app with synthetic candles. Broker balances and real fills are excluded from the screenshots.

<details>
<summary>📊 S&amp;P 500</summary>

![S&P 500 monitor showing the hourly chart and simulated trade ledger](docs/images/sp500.png)

</details>

<details>
<summary>💻 Nasdaq</summary>

![Nasdaq monitor showing the hourly chart and simulated trade ledger](docs/images/nasdaq.png)

</details>

<details>
<summary>🟡 Gold</summary>

![Gold monitor showing the hourly chart and simulated trade ledger](docs/images/gold.png)

</details>

<details>
<summary>⚪ Silver</summary>

![Silver monitor showing the hourly chart and simulated trade ledger](docs/images/silver.png)

</details>

<details>
<summary>₿ Bitcoin</summary>

![Bitcoin monitor showing the hourly chart and simulated trade ledger](docs/images/bitcoin.png)

</details>

### Enable IG orders

Set `EnableOrders` to `true` and restart to submit orders to IG Demo. The worker waits for the hourly close above the previous 20-session high and the 30-session moving average. It screens out large spreads and entries that have moved substantially above the signal close. It submits a long with a broker-side stop and only tightens the stop while managing the position. Existing positions or working orders on the selected account block new entries. Use a dedicated account so another trader or integration cannot open an unrelated position at the same time.

To choose live trading, stop the demo worker, reconcile any remaining demo position, set `Ig:Mode` to `Live`, and supply the live credentials, account ID, EPICs and sizes. Restart initially with orders disabled to check the feed. Keep one instance running per account. An unresolved order reference blocks additional entries. Reconcile it against IG before editing the journal.

Compare **Original breakout** with **Confirmed breakout** on the same candles using the replay selector. The new rules are intended to filter intrabar false breaks, but their performance on unseen data after spreads and financing has not been established. IG account connectivity and real order execution require testing on your demo account.

[IG API setup](https://labs.ig.com/getting-started.html) · [IG REST guide](https://labs.ig.com/rest-trading-api-guide.html)
