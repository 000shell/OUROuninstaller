/*
    Copyright (c) 2018 Marcin Szeniak (https://github.com/Klocman/)
    Apache License Version 2.0
*/

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Management;
using Klocman.Extensions;
using UninstallTools.Factory.InfoAdders;

namespace UninstallTools.Factory
{
    internal static class FactoryThreadedHelpers
    {
        public static int MaxThreadsPerDrive = 2;

        public static IList<ApplicationUninstallerEntry> DriveApplicationScan(
            ListGenerationProgress.ListGenerationCallback progressCallback,
            List<string> dirsToSkip,
            List<DirectoryInfo> itemsToScan)
        {
            var dividedItems = SplitByPhysicalDrives(itemsToScan, d => d);

            void GetUninstallerEntriesThread(DirectoryInfo data, List<ApplicationUninstallerEntry> state)
            {
                if (UninstallToolsGlobalConfig.IsSystemDirectory(data) ||
                    data.Name.StartsWith("Windows", StringComparison.InvariantCultureIgnoreCase))
                    return;

                var detectedEntries = DirectoryFactory.TryCreateFromDirectory(data, dirsToSkip).ToList();

                ApplicationUninstallerFactory.MergeResults(state, detectedEntries, null);
            }

            var workSpreader = new ThreadedWorkSpreader<DirectoryInfo, List<ApplicationUninstallerEntry>>
                (MaxThreadsPerDrive, GetUninstallerEntriesThread, list => new List<ApplicationUninstallerEntry>(list.Count), data => data.FullName);

            workSpreader.Start(dividedItems, progressCallback);

            var results = new List<ApplicationUninstallerEntry>();

            foreach (var workerResults in workSpreader.Join())
                ApplicationUninstallerFactory.MergeResults(results, workerResults, null);

            return results;
        }

        public static void GenerateMissingInformation(IList<ApplicationUninstallerEntry> entries, 
            InfoAdderManager infoAdder, IList<Guid> msiProducts, bool skipRunLast, 
            ListGenerationProgress.ListGenerationCallback progressCallback)
        {
            void WorkLogic(ApplicationUninstallerEntry entry, object state)
            {
                infoAdder.AddMissingInformation(entry, skipRunLast);
                if (msiProducts != null)
                    entry.IsValid = FactoryTools.CheckIsValid(entry, msiProducts);
            }

            var workSpreader = new ThreadedWorkSpreader<ApplicationUninstallerEntry, object>(MaxThreadsPerDrive,
                WorkLogic, list => null, entry => entry.DisplayName ?? entry.RatingId ?? string.Empty);

            var sw = Stopwatch.StartNew();
            var cDrive = new DirectoryInfo(Environment.SystemDirectory).Root;
            var dividedItems = SplitByPhysicalDrives(entries, entry =>
            {
                var loc = entry.InstallLocation ?? entry.UninstallerLocation;
                if (!string.IsNullOrEmpty(loc))
                {
                    try
                    {
                        return new DirectoryInfo(loc);
                    }
                    catch (SystemException ex)
                    {
                        Trace.WriteLine(ex);
                    }
                }
                return cDrive;
            });

            Trace.WriteLine($"[Performance] Split by drives: {sw.ElapsedMilliseconds}ms");
            sw.Restart();
            workSpreader.Start(dividedItems, progressCallback);
            workSpreader.Join();
            Trace.WriteLine($"[Performance] Info adders on {entries.Count} entries: {sw.ElapsedMilliseconds}ms");
        }

        // Logical drive root to physical disk. WMI takes ~250 ms on the first call, so it is read once per run.
        // A drive plugged in later only lands in the leftover group, which changes parallelism, not results.
        private static readonly Lazy<List<KeyValuePair<string, string>>> DriveMap = new(GetDriveMap);

        internal static void WarmUp() => System.Threading.Tasks.Task.Run(() => DriveMap.Value);

        /// <summary>Null when WMI fails.</summary>
        private static List<KeyValuePair<string, string>> GetDriveMap()
        {
            try
            {
                using (var searcherDtp = new ManagementObjectSearcher("root\\CIMV2", "SELECT * FROM Win32_DiskDriveToDiskPartition"))
                using (var searcherLtp = new ManagementObjectSearcher("root\\CIMV2", "SELECT * FROM Win32_LogicalDiskToPartition"))
                {
                    var dtp = searcherDtp.Get().Cast<ManagementObject>().Select(queryObj => new
                    {
                        Drive = queryObj["Antecedent"] as string,
                        Partition = queryObj["Dependent"] as string
                    });

                    var ltp = searcherLtp.Get().Cast<ManagementObject>().Select(queryObj => new
                    {
                        Partition = queryObj["Antecedent"] as string,
                        LogicalDrive = queryObj["Dependent"] as string
                    });

                    return ltp.Join(dtp, arg => arg.Partition, arg => arg.Partition, (x, y) => new KeyValuePair<string, string>(
                        x.LogicalDrive.Split(new[] { '"' }, StringSplitOptions.RemoveEmptyEntries).LastOrDefault()?.Append(@"\"),
                        y.Drive)).Where(x => !string.IsNullOrEmpty(x.Key)).ToList();
                }
            }
            catch (Exception ex)
            {
                // Any failure only costs parallelism; Lazy would otherwise rethrow it on every scan
                Trace.WriteLine(@"Failed to get logical disk to physical drive relationships - " + ex);
                return null;
            }
        }

        private static IList<IList<TData>> SplitByPhysicalDrives<TData>(IList<TData> itemsToScan, Func<TData, DirectoryInfo> locationGetter)
        {
            var output = new List<IList<TData>>();
            var driveMap = DriveMap.Value;
            if (driveMap == null)
            {
                output.Add(itemsToScan);
                return output;
            }
            try
            {
                var correlatedDriveList = driveMap.Select(x => new { LogicalName = x.Key, Drive = x.Value }).GroupBy(x => x.Drive);

                var inputList = itemsToScan.Select(x => new { locationGetter(x).Root.Name, x }).ToList();
                foreach (var logicalDriveGroup in correlatedDriveList)
                {
                    var filteredByPhysicalDrive = inputList.Where(x =>
                        logicalDriveGroup.Any(y =>
                            y.LogicalName.Equals(x.Name, StringComparison.OrdinalIgnoreCase))).ToList();

                    inputList.RemoveAll(filteredByPhysicalDrive);
                    output.Add(filteredByPhysicalDrive.Select(x => x.x).ToList());
                }
                // Bundle leftovers as a single drive
                output.Add(inputList.Select(x => x.x).ToList());
            }
            catch (SystemException ex)
            {
                Trace.WriteLine(@"Failed to split entries by physical drive - " + ex);
                output.Clear();
                output.Add(itemsToScan);
            }
            return output;
        }
    }
}