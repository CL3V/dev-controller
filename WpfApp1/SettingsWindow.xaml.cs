using System.Windows;

namespace WpfApp1
{
    public partial class SettingsWindow : Window
    {
        public AppSettings Settings { get; private set; }

        public SettingsWindow(AppSettings currentSettings)
        {
            InitializeComponent();
            Settings = new AppSettings
            {
                LocalBenchPath = currentSettings.LocalBenchPath,
                DockerComposePath = currentSettings.DockerComposePath,
                DockerContainerName = currentSettings.DockerContainerName,
                DockerBenchPath = currentSettings.DockerBenchPath,
                SudoPassword = currentSettings.SudoPassword
            };

            // Load current settings into UI
            LocalBenchPathTextBox.Text = Settings.LocalBenchPath;
            DockerComposePathTextBox.Text = Settings.DockerComposePath;
            DockerContainerNameTextBox.Text = Settings.DockerContainerName;
            DockerBenchPathTextBox.Text = Settings.DockerBenchPath;
            SudoPasswordBox.Password = Settings.SudoPassword;
        }

        private void SaveButton_Click(object sender, RoutedEventArgs e)
        {
            // Update settings from UI
            Settings.LocalBenchPath = LocalBenchPathTextBox.Text;
            Settings.DockerComposePath = DockerComposePathTextBox.Text;
            Settings.DockerContainerName = DockerContainerNameTextBox.Text;
            Settings.DockerBenchPath = DockerBenchPathTextBox.Text;
            Settings.SudoPassword = SudoPasswordBox.Password;

            DialogResult = true;
            Close();
        }

        private void CancelButton_Click(object sender, RoutedEventArgs e)
        {
            DialogResult = false;
            Close();
        }
    }
}
