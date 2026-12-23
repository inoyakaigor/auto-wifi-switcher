using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Microsoft.Win32;

using Windows.Devices.WiFi;
using Windows.Networking.Connectivity;

namespace AutoWiFiSwitcher;

/// <summary>
/// Follows the Wi-Fi networks Windows sees and switches to the highest-priority one in range.
/// No polling by default: Windows scans on its own and raises AvailableNetworksChanged.
/// All events come on background threads.
/// </summary>
internal sealed class WifiWatcher(Func<Settings> settings)
{
	private static readonly TimeSpan FirstRetry = TimeSpan.FromMinutes(1);
	private static readonly TimeSpan MaxRetry = TimeSpan.FromMinutes(30);
	private static readonly TimeSpan Settle = TimeSpan.FromSeconds(15);

	private readonly SemaphoreSlim _gate = new(1, 1);
	private readonly HashSet<string> _suggested = [];
	private readonly Dictionary<string, (DateTime RetryAt, TimeSpan Delay)> _failed = [];
	private DateTime _settledAt;
	private WiFiAdapter? _adapter;

	/// <summary>SSID → signal bars of every network in range.</summary>
	public IReadOnlyDictionary<string, int> Visible { get; private set; } = new Dictionary<string, int>();
	public string? ConnectedSsid { get; private set; }
	public bool LocationDenied { get; private set; }

	/// <summary>
	/// True while a scan could find a better network: not connected, or on a listed network that is not the first.
	/// On an unlisted network the watcher never switches, so there is nothing to look for.
	/// </summary>
	public bool CouldSwitchToBetter
	{
		get
		{
			var priority = settings().Priority;
			var connected = ConnectedSsid;
			return priority.Count > 0
				&& (connected is null || (connected != priority[0] && priority.Contains(connected)));
		}
	}

	public event Action? StateChanged;
	public event Action<string>? Switched;
	public event Action<string>? UnknownNetwork;

	public async Task StartAsync()
	{
		var access = await WiFiAdapter.RequestAccessAsync();
		LocationDenied = access != WiFiAccessStatus.Allowed;
		if (!LocationDenied)
			_adapter = (await WiFiAdapter.FindAllAdaptersAsync()).FirstOrDefault();
		Log.Write($"start: access={access}, adapter={(_adapter is null ? "none" : "found")}");

		if (_adapter is null)
		{
			StateChanged?.Invoke();
			return;
		}

		_adapter.AvailableNetworksChanged += (_, _) => _ = EvaluateAsync("networks changed");
		NetworkInformation.NetworkStatusChanged += _ => _ = EvaluateAsync("network status changed");
		await ScanAsync();
	}

	public async Task ScanAsync()
	{
		if (_adapter is null)
			return;
		try
		{
			await _adapter.ScanAsync();
		}
		catch (UnauthorizedAccessException)
		{
			LocationDenied = true;
			Log.Write("scan: access denied");
		}
		await EvaluateAsync("scan");
	}

	/// <summary>Lets a dismissed suggestion come back, e.g. after the user removed the network from the list.</summary>
	public void ForgetSuggestion(string ssid)
	{
		lock (_suggested)
			_suggested.Remove(ssid);
	}

	private async Task EvaluateAsync(string reason)
	{
		if (_adapter is null)
			return;

		await _gate.WaitAsync();
		try
		{
			var networks = _adapter.NetworkReport.AvailableNetworks
				.Where(n => !string.IsNullOrEmpty(n.Ssid))
				.GroupBy(n => n.Ssid)
				.ToDictionary(g => g.Key, g => g.MaxBy(n => n.SignalBars)!);

			var profile = await _adapter.NetworkAdapter.GetConnectedProfileAsync();
			var connected = profile?.IsWlanConnectionProfile == true
				? profile.WlanConnectionProfileDetails.GetConnectedSsid()
				: null;
			if (string.IsNullOrEmpty(connected))
				connected = null;

			Visible = networks.ToDictionary(kv => kv.Key, kv => (int)kv.Value.SignalBars);
			ConnectedSsid = connected;
			LocationDenied = IsLocationDeniedInSettings() || (connected is not null && networks.Count == 0);
			StateChanged?.Invoke();

			var s = settings();
			var known = string.Join(", ", s.Priority.Where(networks.ContainsKey).Select(n => $"{n}({networks[n].SignalBars})"));
			Log.Write($"{reason}: connected={connected ?? "none"}, in range from list=[{known}], all in range={networks.Count}");
			if (connected is not null && !s.Priority.Contains(connected))
			{
				bool isNew;
				lock (_suggested)
					isNew = _suggested.Add(connected);
				if (s.SuggestUnknown && !s.Ignored.Contains(connected) && isNew)
					UnknownNetwork?.Invoke(connected);
				Log.Write($"  {connected} is not in the list, staying");
				return;
			}

			// ponytail: no hysteresis — a target on the edge of range may flip back and forth; add a SignalBars >= 2 floor if that happens.
			var target = s.Priority.FirstOrDefault(networks.ContainsKey);
			if (target is null || target == connected)
				return;

			// A wrong password would fail on every event and drop the current connection each time,
			// so a failed network rests: 1 min, then doubling up to 30 min.
			if (_failed.TryGetValue(target, out var failed) && DateTime.UtcNow < failed.RetryAt)
			{
				Log.Write($"  {target} failed recently, next try at {failed.RetryAt.ToLocalTime():HH:mm:ss}");
				return;
			}

			// Right after a connect Windows reports no connected network for a few seconds, and every
			// status change in that time would start the same connect again. Let it settle first.
			if (DateTime.UtcNow < _settledAt)
			{
				Log.Write("  last connect is still settling, skipping");
				return;
			}

			Log.Write($"  connecting to {target}");
			var result = await _adapter.ConnectAsync(networks[target], WiFiReconnectionKind.Automatic);
			Log.Write($"  {target}: {result.ConnectionStatus}");
			_settledAt = DateTime.UtcNow + Settle;
			_ = Task.Delay(Settle).ContinueWith(_ => EvaluateAsync("settled"));
			if (result.ConnectionStatus == WiFiConnectionStatus.Success)
			{
				_failed.Remove(target);
				Switched?.Invoke(target);
			}
			else
			{
				// Typical case: a phone hotspot that isn't up yet. Nothing else may trigger a new
				// evaluation while the current connection is stable, so scan again when the rest ends.
				var delay = failed.Delay == default ? FirstRetry : TimeSpan.FromTicks(Math.Min(failed.Delay.Ticks * 2, MaxRetry.Ticks));
				_failed[target] = (DateTime.UtcNow + delay, delay);
				_ = Task.Delay(delay).ContinueWith(_ => ScanAsync());
				Log.Write($"  next try in {delay.TotalMinutes} min");
			}
		}
		catch (Exception e)
		{
			Log.Write($"  error: {e.GetType().Name}: {e.Message}");
			// The adapter can vanish mid-call (sleep, airplane mode); the next event tries again.
		}
		finally
		{
			_gate.Release();
		}
	}

	/// <summary>
	/// Windows 11 hides Wi-Fi scan results from desktop apps without location access,
	/// and WinRT still reports access as allowed. The consent store tells the truth.
	/// </summary>
	private static bool IsLocationDeniedInSettings()
	{
		const string key = @"Software\Microsoft\Windows\CurrentVersion\CapabilityAccessManager\ConsentStore\location";
		static bool Denied(RegistryKey root, string path) =>
			string.Equals(root.OpenSubKey(path)?.GetValue("Value") as string, "Deny", StringComparison.OrdinalIgnoreCase);

		return Denied(Registry.LocalMachine, key) || Denied(Registry.CurrentUser, key) || Denied(Registry.CurrentUser, key + @"\NonPackaged");
	}
}
