using System;
using System.IO;
using System.Windows;
using System.Windows.Threading;
using Livestream.Monitor.Core;
using Livestream.Monitor.Core.Settings;
using Livestream.Monitor.Core.UI;
using Livestream.Monitor.Core.Utility;
using Livestream.Monitor.Model.ApiClients;
using Livestream.Monitor.Model.Monitoring;
using Livestream.Monitor.WPF.ViewModels;

namespace Livestream.Monitor.WPF
{
    /// <summary>
    /// Interaction logic for App.xaml
    /// </summary>
    public partial class App
    {
        internal const string Unique = "Livestream Monitor";

        internal static SettingsHandler SettingsHandler { get; private set; }
        internal static ApiClientFactory ApiClientFactory { get; private set; }
        internal static MonitoredStreamsFileHandler FileHandler { get; private set; }
        internal static MonitorStreamsModel StreamsModel { get; private set; }

        // Where machine-local state is kept: in local application data for the default profile, otherwise with the profile's other data.
        private static string localDataDirectory = "";

        internal static string WindowLocationPath => Path.Combine(localDataDirectory, WindowLocationFile.FileName);
        private static string CachePath => Path.Combine(localDataDirectory, CacheHandler.CacheFileName);

        [STAThread]
        public static void Main(string[] args)
        {
            // Settings, followed streams and error logs are files in the working directory, which a launch from another
            // directory would otherwise create there. The default profile lives in local application data, since the
            // program folder is usually not writable.
            const string DataDirectoryOption = "--data-directory";
            var index = Array.IndexOf(args, DataDirectoryOption);
            var isDefaultProfile = index < 0 || index + 1 >= args.Length;
            var dataDirectory = isDefaultProfile
                ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Livestream Monitor")
                : args[index + 1];

            if (isDefaultProfile)
            {
                Directory.CreateDirectory(dataDirectory);
                localDataDirectory = dataDirectory;
            }

            Directory.SetCurrentDirectory(dataDirectory);

            var dispatcher = Dispatcher.CurrentDispatcher;

            using var instance = SingleInstance.Claim(Unique, () => dispatcher.BeginInvoke(ShowWindows));
            if (instance == null) return;

            // Only the launch that holds the instance moves the legacy files. A launch that hands off to a running older version
            // leaves the files to that version.
            if (localDataDirectory.Length > 0)
            {
                LegacyDataFile.Move(WindowLocationFile.FileName, WindowLocationPath);
                LegacyDataFile.Move(CacheHandler.CacheFileName, CachePath);
            }

            // Start querying channels while WPF loads resources and the first view.
            ExternalAPIs.HttpClientExtensions.PreconnectProviderApis();
            CreateServices();
            StreamsModel.BeginInitialQuery();

            var application = new App();
            application.InitializeComponent();
            application.Run();
        }

        internal static void CreateServices()
        {
            SettingsHandler = new SettingsHandler();
            ApiClientFactory = new ApiClientFactory(SettingsHandler, CachePath);
            FileHandler = new MonitoredStreamsFileHandler(ApiClientFactory);
            StreamsModel = new MonitorStreamsModel(FileHandler, SettingsHandler, ApiClientFactory);
        }

        // A later launch brings the running windows to the foreground.
        private static void ShowWindows()
        {
            foreach (Window window in Current.Windows)
            {
                if (window.DataContext is ShellViewModel shell)
                {
                    shell.ShowWindow();
                    continue;
                }

                if (window.WindowState == WindowState.Minimized)
                {
                    // ReSharper disable once PossibleNullReferenceException -- A running app has a main window.
                    Current.MainWindow.Show();
                    window.WindowState = WindowState.Normal;
                }

                window.Activate();
            }
        }
    }
}
