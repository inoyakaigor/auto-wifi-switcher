using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace AutoWiFiSwitcher;

/// <summary>
/// Wi-Fi profiles saved in Windows, in Windows' own priority order.
/// WinRT has no API for this, and netsh output is localized, so it goes through wlanapi.dll.
/// </summary>
internal static class WlanProfiles
{
	public static List<string> Get()
	{
		var result = new List<string>();
		if (WlanOpenHandle(2, IntPtr.Zero, out _, out var handle) != 0)
			return result;

		try
		{
			if (WlanEnumInterfaces(handle, IntPtr.Zero, out var interfaces) != 0)
				return result;
			try
			{
				// WLAN_INTERFACE_INFO_LIST: count, index, then WLAN_INTERFACE_INFO[] (GUID + WCHAR[256] + state = 532 bytes).
				int count = Marshal.ReadInt32(interfaces);
				for (int i = 0; i < count; i++)
				{
					var guid = Marshal.PtrToStructure<Guid>(interfaces + 8 + i * 532);
					if (WlanGetProfileList(handle, ref guid, IntPtr.Zero, out var profiles) != 0)
						continue;
					try
					{
						// WLAN_PROFILE_INFO_LIST: count, index, then WLAN_PROFILE_INFO[] (WCHAR[256] + flags = 516 bytes).
						int n = Marshal.ReadInt32(profiles);
						for (int j = 0; j < n; j++)
						{
							var name = Marshal.PtrToStringUni(profiles + 8 + j * 516);
							if (!string.IsNullOrEmpty(name) && !result.Contains(name))
								result.Add(name);
						}
					}
					finally { WlanFreeMemory(profiles); }
				}
			}
			finally { WlanFreeMemory(interfaces); }
		}
		finally { WlanCloseHandle(handle, IntPtr.Zero); }

		return result;
	}

	[DllImport("wlanapi.dll")]
	private static extern uint WlanOpenHandle(uint clientVersion, IntPtr reserved, out uint negotiatedVersion, out IntPtr clientHandle);

	[DllImport("wlanapi.dll")]
	private static extern uint WlanCloseHandle(IntPtr clientHandle, IntPtr reserved);

	[DllImport("wlanapi.dll")]
	private static extern uint WlanEnumInterfaces(IntPtr clientHandle, IntPtr reserved, out IntPtr interfaceList);

	[DllImport("wlanapi.dll")]
	private static extern uint WlanGetProfileList(IntPtr clientHandle, ref Guid interfaceGuid, IntPtr reserved, out IntPtr profileList);

	[DllImport("wlanapi.dll")]
	private static extern void WlanFreeMemory(IntPtr memory);
}
