using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;

namespace AutoWiFiSwitcher;

/// <summary>
/// The watcher reads these lists on a background thread while the UI edits them.
/// So lists are never mutated in place: every change assigns a new list.
/// </summary>
internal sealed class Settings
{
	public IReadOnlyList<string> Priority { get; set; } = [];
	public IReadOnlyList<string> Ignored { get; set; } = [];
	public bool ForceScan { get; set; }
	public bool SuggestUnknown { get; set; } = true;
	public bool NotifySwitch { get; set; } = true;
	public bool WriteLog { get; set; }

	public static readonly string DataDirectory = Path.Combine(
		Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
		"Igor Zviagintsev", "Auto Wi-Fi Switcher");

	private static readonly string FilePath = Path.Combine(DataDirectory, "settings.json");

	private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
	{
		WriteIndented = true,
		// Keep SSIDs readable in the file: "Durmitor's", not "Durmitor's".
		Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
	};

	/// <summary>Returns null when there is no settings file yet (first run).</summary>
	public static Settings? Load()
	{
		if (!File.Exists(FilePath))
			return null;
		return JsonSerializer.Deserialize<Settings>(File.ReadAllText(FilePath), Json) ?? new Settings();
	}

	public void Save()
	{
		Directory.CreateDirectory(DataDirectory);
		File.WriteAllText(FilePath, JsonSerializer.Serialize(this, Json));
	}
}
