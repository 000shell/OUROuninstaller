/*
    Bridge to bcu_ffi.dll (Rust port of the registry/Steam/Store factories and of most junk scanners).
    If the DLL is missing, fails to load, returns nothing, or BCU_NO_RUST is set, every caller
    falls back to the original C# code, so behaviour stays the same without it.
    Apache License Version 2.0
*/

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.Json.Serialization;
using Klocman.IO;
using Klocman.Tools;
using UninstallTools.Junk;
using UninstallTools.Junk.Confidence;
using UninstallTools.Junk.Containers;

namespace UninstallTools
{
    internal static class RustBridge
    {
        private const string Dll = "bcu_ffi.dll";

        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] private static extern IntPtr bcu_registry_json();
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] private static extern IntPtr bcu_steam_json();
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] private static extern IntPtr bcu_store_json();
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] private static extern IntPtr bcu_junk_json(byte[] target, byte[] all);
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] private static extern IntPtr bcu_msi_files_json();
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] private static extern void bcu_free(IntPtr s);

        public static bool Available { get; } = Probe();

        private static bool Probe()
        {
            if (!string.IsNullOrEmpty(Environment.GetEnvironmentVariable("BCU_NO_RUST")))
                return false;
            var path = Path.Combine(AppContext.BaseDirectory, Dll);
            var ok = File.Exists(path) && NativeLibrary.TryLoad(path, out _);
            Trace.WriteLine(ok ? "[Rust] bcu_ffi.dll loaded" : "[Rust] bcu_ffi.dll not available, using C# code");
            return ok;
        }

        private static readonly JsonSerializerOptions Json = new()
        {
            Converters = { new JsonStringEnumConverter() },
        };

        private static string Call(Func<IntPtr> f)
        {
            if (!Available) return null;
            try
            {
                var p = f();
                if (p == IntPtr.Zero) return null;
                try { return Marshal.PtrToStringUTF8(p); }
                finally { bcu_free(p); }
            }
            catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException)
            {
                Trace.WriteLine("[Rust] call failed, using C# code: " + ex.Message);
                return null;
            }
        }

        private static System.Threading.Tasks.Task<Dictionary<Guid, string[]>> _earlyMsiProductFiles;

        /// <summary>Starts reading the MSI component files before the first scan needs them.</summary>
        public static void WarmUp()
        {
            if (Available)
                _earlyMsiProductFiles = System.Threading.Tasks.Task.Run(MsiProductFiles);
        }

        /// <summary>The warmed-up result the first time (used only once, so later scans see fresh data), else a new read.</summary>
        public static System.Threading.Tasks.Task<Dictionary<Guid, string[]>> TakeMsiProductFiles()
        {
            return System.Threading.Interlocked.Exchange(ref _earlyMsiProductFiles, null)
                   ?? System.Threading.Tasks.Task.Run(MsiProductFiles);
        }

        /// <summary>
        /// Component file paths of every MSI product, keyed by product code, read straight from the registry.
        /// Only paths that exist. Null when Rust is unavailable: use MsiTools.GetInstalledComponentPaths then.
        /// </summary>
        public static Dictionary<Guid, string[]> MsiProductFiles()
        {
            var sw = Stopwatch.StartNew();
            try
            {
                var json = Call(bcu_msi_files_json);
                if (string.IsNullOrEmpty(json)) return null;
                var result = new Dictionary<Guid, string[]>();
                foreach (var x in JsonSerializer.Deserialize<Dictionary<string, string[]>>(json) ?? new())
                {
                    if (Guid.TryParse(x.Key, out var guid) && x.Value != null)
                        result[guid] = x.Value;
                }
                Trace.WriteLine($"[Performance] Rust MSI component files of {result.Count} products in {sw.ElapsedMilliseconds}ms");
                return result;
            }
            catch (Exception ex)
            {
                // Runs in a background task that every MSI entry waits on: never let it fault
                Trace.WriteLine("[Rust] MSI file list failed, using C# code: " + ex.Message);
                return null;
            }
        }

        // Same field names as bcu-core's UninstallerEntry JSON
        private sealed class Dto
        {
            public string DisplayName { get; set; }
            public string DisplayVersion { get; set; }
            public string Publisher { get; set; }
            public string Comment { get; set; }
            public string AboutUrl { get; set; }
            public string InstallLocation { get; set; }
            public string InstallSource { get; set; }
            public string InstallDate { get; set; }
            public ulong EstimatedSizeKb { get; set; }
            public string UninstallString { get; set; }
            public string QuietUninstallString { get; set; }
            public UninstallerType UninstallerKind { get; set; }
            public string UninstallerLocation { get; set; }
            public MachineType Is64Bit { get; set; }
            public bool IsProtected { get; set; }
            public bool IsRegistered { get; set; }
            public bool IsOrphaned { get; set; }
            public bool IsUpdate { get; set; }
            public bool IsValid { get; set; }
            public bool SystemComponent { get; set; }
            public string RegistryKeyName { get; set; }
            public string RegistryPath { get; set; }
            public string ParentKeyName { get; set; }
            public string BundleProviderKey { get; set; }
            public string DisplayIcon { get; set; }
            public string ModifyPath { get; set; }
        }

        private static ApplicationUninstallerEntry ToEntry(Dto d)
        {
            var e = new ApplicationUninstallerEntry
            {
                RawDisplayName = d.DisplayName,
                DisplayVersion = d.DisplayVersion,
                Publisher = d.Publisher,
                Comment = d.Comment,
                AboutUrl = d.AboutUrl,
                InstallLocation = d.InstallLocation,
                InstallSource = d.InstallSource,
                EstimatedSize = d.EstimatedSizeKb > 0 ? FileSize.FromKilobytes((long)d.EstimatedSizeKb) : FileSize.Empty,
                UninstallString = d.UninstallString,
                QuietUninstallString = d.QuietUninstallString,
                UninstallerKind = d.UninstallerKind,
                Is64Bit = d.Is64Bit,
                IsProtected = d.IsProtected,
                IsRegistered = d.IsRegistered,
                IsOrphaned = d.IsOrphaned,
                IsUpdate = d.IsUpdate,
                IsValid = d.IsValid,
                SystemComponent = d.SystemComponent,
                RegistryKeyName = d.RegistryKeyName,
                RegistryPath = d.RegistryPath,
                ParentKeyName = d.ParentKeyName,
                DisplayIcon = d.DisplayIcon,
                ModifyPath = d.ModifyPath,
            };
            // Set after UninstallString, whose setter derives it
            if (!string.IsNullOrEmpty(d.UninstallerLocation))
                e.UninstallerLocation = d.UninstallerLocation;
            if (DateTime.TryParse(d.InstallDate, out var date))
                e.InstallDate = date;
            if (GuidTools.GuidTryParse(d.BundleProviderKey, out var guid))
                e.BundleProviderKey = guid;
            return e;
        }

        private static List<ApplicationUninstallerEntry> Entries(Func<IntPtr> f)
        {
            var text = Call(f);
            if (string.IsNullOrEmpty(text)) return null;
            try
            {
                return JsonSerializer.Deserialize<List<Dto>>(text, Json)?.Select(ToEntry).ToList();
            }
            catch (JsonException ex)
            {
                Trace.WriteLine("[Rust] bad JSON, using C# code: " + ex.Message);
                return null;
            }
        }

        /// <summary>Replacement for RegistryFactory (raw registry data; InfoAdders still run in C#). Null = use C#.</summary>
        public static List<ApplicationUninstallerEntry> RegistryEntries() => Entries(bcu_registry_json);

        /// <summary>Replacement for SteamFactory (works without SteamHelper.exe). Null = use C#.</summary>
        public static List<ApplicationUninstallerEntry> SteamEntries()
        {
            var list = Entries(bcu_steam_json);
            if (list == null) return null;
            foreach (var e in list)
            {
                // SteamFactory identifies games by RatingId ("Steam App <id>") and leaves RegistryKeyName empty
                e.RatingId = e.RegistryKeyName;
                e.RegistryKeyName = null;
            }
            return list;
        }

        /// <summary>Replacement for StoreAppFactory (works without StoreAppHelper.exe). Null = use C#.</summary>
        public static List<ApplicationUninstallerEntry> StoreEntries()
        {
            var list = Entries(bcu_store_json);
            if (list == null) return null;
            foreach (var e in list)
            {
                var fullName = e.Comment ?? e.RegistryKeyName ?? string.Empty;
                var sep = fullName.IndexOf('_');
                e.CacheIdOverride = fullName;
                e.RatingId = sep >= 0 ? fullName.Substring(0, sep) : fullName;
                e.RegistryKeyName = null;
            }
            return list;
        }

        // Rust scanner name -> C# junk creator that would have found the same item
        private static readonly Dictionary<string, string> ScannerToCreator = new()
        {
            ["Install location"] = "InstallLocationScanner",
            ["Uninstaller location"] = "UninstallerLocationScanner",
            ["Drive"] = "CommonDriveJunkScanner",
            ["Uninstaller key"] = "UninstallerKeySearcher",
            ["Registry"] = "SoftwareRegKeyScanner",
            ["Prefetch"] = "PrefetchScanner",
            ["Error reports"] = "WerScanner",
            ["Event log"] = "EventLogScanner",
            ["Firewall rule"] = "FirewallRuleScanner",
            ["App compatibility"] = "AppCompatFlagScanner",
            ["Shortcut"] = "ShortcutJunk",
            ["Steam"] = "SteamFactory",
            // "Startup" is left to the C# StartupJunk scanner, which can disable entries properly
        };

        /// <summary>Junk creators whose work the Rust scan replaces.</summary>
        public static bool Replaces(IJunkCreator creator) =>
            Available && ScannerToCreator.ContainsValue(creator.GetType().Name);

        private static object ToJunkDto(ApplicationUninstallerEntry e) => new
        {
            e.DisplayName,
            e.DisplayVersion,
            e.Publisher,
            e.InstallLocation,
            e.InstallSource,
            UninstallString = e.UninstallString,
            e.UninstallerLocation,
            UninstallerKind = e.UninstallerKind.ToString(),
            e.IsRegistered,
            e.IsValid,
            e.SystemComponent,
            // Steam games carry their app id in RatingId
            RegistryKeyName = e.UninstallerKind == UninstallerType.Steam ? e.RatingId : e.RegistryKeyName,
            e.RegistryPath,
            BundleProviderKey = e.BundleProviderKey == Guid.Empty ? null : e.BundleProviderKey.ToString("B").ToUpperInvariant(),
            // Same exe list BCU's own Prefetch/WER scanners use (null there means no results)
            SortedExecutables = e.SortedExecutables ?? Array.Empty<string>(),
        };

        private sealed class JunkDto
        {
            public string Kind { get; set; }
            public string Path { get; set; }
            public string Value { get; set; }
            public string Scanner { get; set; }
            public List<RecordDto> Confidence { get; set; }
        }

        private sealed class RecordDto
        {
            public int Change { get; set; }
            public string Reason { get; set; }
        }

        private static readonly JsonSerializerOptions JunkJson = new() { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower };

        /// <summary>
        /// Leftovers of every target found by the Rust scanners, attributed to the matching C# creator.
        /// Null = Rust unavailable, run the C# scanners instead.
        /// </summary>
        public static List<IJunkResult> FindJunk(IEnumerable<ApplicationUninstallerEntry> targets,
            ICollection<ApplicationUninstallerEntry> all, IList<IJunkCreator> creators)
        {
            if (!Available) return null;
            var byName = creators.ToDictionary(c => c.GetType().Name, c => c);
            var allJson = Utf8(JsonSerializer.Serialize(all.Select(ToJunkDto)));
            var results = new List<IJunkResult>();
            foreach (var target in targets)
            {
                var text = Call(() => bcu_junk_json(Utf8(JsonSerializer.Serialize(ToJunkDto(target))), allJson));
                if (string.IsNullOrEmpty(text)) return null;
                List<JunkDto> items;
                try { items = JsonSerializer.Deserialize<List<JunkDto>>(text, JunkJson); }
                catch (JsonException) { return null; }
                foreach (var item in items ?? new List<JunkDto>())
                {
                    if (!ScannerToCreator.TryGetValue(item.Scanner ?? "", out var creatorName)
                        || !byName.TryGetValue(creatorName, out var creator))
                        continue;
                    JunkResultBase junk = item.Kind switch
                    {
                        "Directory" => new FileSystemJunk(new DirectoryInfo(item.Path), target, creator),
                        "File" => new FileSystemJunk(new FileInfo(item.Path), target, creator),
                        "RegistryKey" => new RegistryKeyJunk(item.Path, target, creator),
                        "RegistryValue" => new RegistryValueJunk(item.Path, item.Value, target, creator),
                        _ => null
                    };
                    if (junk == null) continue;
                    foreach (var r in item.Confidence ?? new List<RecordDto>())
                        junk.Confidence.Add(new ConfidenceRecord(r.Change, r.Reason));
                    results.Add(junk);
                }
            }
            return results;
        }

        private static byte[] Utf8(string s)
        {
            var bytes = System.Text.Encoding.UTF8.GetBytes(s);
            Array.Resize(ref bytes, bytes.Length + 1); // NUL terminator
            return bytes;
        }
    }
}
