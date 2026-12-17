using System.Globalization;
using System.Threading;

namespace BulkCrapUninstaller
{
    public static class CultureConfigurator
    {
        /// <summary>
        /// OUROuninstaller is English only: the UI language is en-US on every thread, whatever the Windows language.
        /// Dates and numbers keep the Windows regional format (CurrentCulture is left alone).
        /// </summary>
        public static void SetupCulture()
        {
            var english = CultureInfo.GetCultureInfo("en-US");
            CultureInfo.DefaultThreadCurrentUICulture = english;
            Thread.CurrentThread.CurrentUICulture = english;
        }
    }
}
