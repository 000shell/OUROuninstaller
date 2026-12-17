/*
    Copyright (c) 2017 Marcin Szeniak (https://github.com/Klocman/)
    Apache License Version 2.0
*/

using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using BulkCrapUninstaller.Forms;
using Klocman;
using Klocman.Extensions;
using Klocman.Forms;
using Klocman.Forms.Tools;
using Klocman.Tools;
using UninstallTools.Dialogs;

namespace BulkCrapUninstaller
{
    internal static class EntryPoint
    {
        public static bool IsRestarting { get; internal set; }

        private const string MUTEX_NAME = @"Global\OURO-singleinstance";
        private static Mutex _mutex;

        [STAThread]
        public static void Main(string[] args)
        {
            using (LogWriter.StartLogging())
            {
                // Errors stay on this PC: they go to OUROuninstaller.log, UI thread errors also to an error dialog
                AppDomain.CurrentDomain.UnhandledException += (_, e) => Console.WriteLine("Unhandled exception: " + e.ExceptionObject);
                Application.ThreadException += (_, e) =>
                {
                    Console.WriteLine("Unhandled UI exception: " + e.Exception);
                    PremadeDialogs.GenericError(e.Exception);
                };

                try
                {
                    Directory.SetCurrentDirectory(Program.AssemblyLocation.FullName);
                }
                catch (Exception ex)
                {
                    Console.WriteLine(ex);
                }

                try
                {
                    Application.SetCompatibleTextRenderingDefault(false);
                    Application.EnableVisualStyles();
                    // Must run before any window is created; changing it later needs a restart
                    // 0 = light, anything else = dark (2 was "follow system", which was removed)
                    Application.SetColorMode(Properties.Settings.Default.WindowColorMode == 0
                        ? SystemColorMode.Classic
                        : SystemColorMode.Dark);

                    _mutex = new Mutex(true, MUTEX_NAME, out var createdNew);
                    // Started by a theme switch: the old instance releases the lock and fades out after we appear
                    if (!createdNew && Ouro.Handoff.IsIncoming)
                    {
                        try { createdNew = _mutex.WaitOne(15000); }
                        catch (AbandonedMutexException) { createdNew = true; }
                    }
                    Environment.SetEnvironmentVariable(Ouro.Handoff.EnvVar, null);
                    if (!createdNew && Environment.GetEnvironmentVariable("OURO_TEST") == null) // scripted tests may run next to a normal instance
                    {
                        _mutex.Dispose();
                        HandleBeingSecondInstance();
                        return;
                    }

                    SetupDependancies();
                    // Start the parts of the first scan that need no settings while the window is built
                    UninstallTools.Factory.ApplicationUninstallerFactory.WarmUp();
                    Ouro.OuroUi.Init();

                    if(Properties.Settings.Default.WindowDpiAware)
                        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);

                    var startupMgr = args.Contains("/startupmanager", StringComparison.OrdinalIgnoreCase) || 
                                     args.Contains("/sm", StringComparison.OrdinalIgnoreCase);

                    if (startupMgr)
                        Application.Run(StartupManagerWindow.ShowManagerWindow());
                    else
                        Application.Run(new MainWindow());
                }
                finally
                {
                    ProcessShutdown();
                }
            }
        }

        private static void ProcessShutdown()
        {
            if (!IsRestarting && !_mutex.SafeWaitHandle.IsClosed)
                ReleaseInstanceLock(); // not owned when a test instance runs next to the real one
            _mutex.Dispose();
        }

        /// <summary>Lets a new instance start while this one is still fading out (theme switch).</summary>
        internal static void ReleaseInstanceLock()
        {
            try { _mutex.ReleaseMutex(); }
            catch (ApplicationException) { }
        }

        internal static void ReacquireInstanceLock()
        {
            try { _mutex.WaitOne(0); }
            catch (AbandonedMutexException) { }
        }

        public static void Restart()
        {
            try
            {
                IsRestarting = true;

                ReleaseInstanceLock();
                Application.Restart();
            }
            catch (Exception ex)
            {
                PremadeDialogs.GenericError(ex);
                IsRestarting = false;
            }
        }



        private static void HandleBeingSecondInstance()
        {
            try
            {
                var location = Assembly.GetAssembly(typeof(EntryPoint))!.Location;
                if (location.EndsWith(".dll")) location = location.Substring(0, location.Length - 3) + "exe";
                var otherBcu = Process.GetProcesses().FirstOrDefault(x =>
                {
                    try
                    {
                        return string.Equals(x.MainModule!.FileName, location, StringComparison.OrdinalIgnoreCase);
                    }
                    catch
                    {
                        return false;
                    }
                });
                var mainWind = otherBcu?.MainWindowHandle;
                if (mainWind != null)
                {
                    try
                    {
                        NativeMethods.SetForegroundWindow(otherBcu.MainWindowHandle.ToInt32());
                    }
                    catch (Exception ex)
                    {
                        PremadeDialogs.GenericError(ex);
                    }
                }
                else
                {
                    CustomMessageBox.ShowDialog(null, new CmbBasicSettings("OUROuninstaller is already running", "OUROuninstaller is already running", "You can start only one instance of OUROuninstaller. Close previous instances and try again. If you don't see the OUROuninstaller window or it's not responding, try closing it with Task Manager.", DrawingTools.ExtractAssociatedIcon(location), "OK"));
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine(ex);
            }
        }

        private static class NativeMethods
        {
            [DllImport("user32.dll")]
            public static extern int SetForegroundWindow(int hwnd);
        }

        private static void SetupDependancies()
        {
            // Order is semi-important, prepare settings should go first.
            Program.PrepareSettings();
            CultureConfigurator.SetupCulture();
            //try
            //{
            //    UpdateSystem.ProcessPendingUpdates();
            //}
            //catch (Exception ex)
            //{
            //    PremadeDialogs.GenericError(ex);
            //}
        }
    }
}
