using System.Diagnostics;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Navigation;
using System.Windows.Shapes;

namespace WpfApp1
{
    /// <summary>
    /// Interaction logic for MainWindow.xaml
    /// </summary>
    public partial class MainWindow : Window
    {
        private AppSettings settings = new AppSettings();
        private Process? benchProcess; // Make it nullable
        
        // Separate console buffers for Docker and Local modes
        private StringBuilder localConsoleBuffer = new StringBuilder();
        private StringBuilder dockerConsoleBuffer = new StringBuilder();
        
        // Separate command execution buffers
        private StringBuilder localCommandBuffer = new StringBuilder();
        private StringBuilder dockerCommandBuffer = new StringBuilder();

        public MainWindow()
        {
            InitializeComponent();
            
            // Wire up event handlers after InitializeComponent to avoid premature event firing
            LocalRadio.Checked += ModeChanged;
            DockerRadio.Checked += ModeChanged;
            
            LoadSettings();
            UpdateStatusBar();
            
            // Initialize command buffers
            LogToCommandConsole("Frappe Bench Controller Started", true);
            LogToCommandConsole($"WSL Available: {CheckWSL()}", true);
            LogToCommandConsole($"Docker Available: {CheckDocker()}\n", true);
            
            LogToCommandConsole("Frappe Bench Controller Started", false);
            LogToCommandConsole($"Docker Available: {CheckDocker()}\n", false);
            
            // Display initial mode console
            RefreshConsoleDisplay();
        }

        private bool CheckWSL()
        {
            try
            {
                var process = Process.Start(new ProcessStartInfo
                {
                    FileName = "wsl",
                    Arguments = "--list",
                    RedirectStandardOutput = true,
                    UseShellExecute = false,
                    CreateNoWindow = true
                });
                process?.WaitForExit();
                return process?.ExitCode == 0;
            }
            catch
            {
                return false;
            }
        }

        private bool CheckDocker()
        {
            try
            {
                var process = Process.Start(new ProcessStartInfo
                {
                    FileName = "wsl",
                    Arguments = "bash -c \"which docker\"",
                    RedirectStandardOutput = true,
                    UseShellExecute = false,
                    CreateNoWindow = true
                });
                process?.WaitForExit();
                return process?.ExitCode == 0;
            }
            catch
            {
                return false;
            }
        }

        private void LoadSettings()
        {
            settings = AppSettings.Load();
            if (PathText != null)
                PathText.Text = $"Path: {GetCurrentPath()}";
        }

        private void UpdateStatusBar()
        {
            if (PathText == null)
                return;

            if (LocalRadio.IsChecked == true)
            {
                PathText.Text = $"Local Path: {settings.LocalBenchPath}";
            }
            else
            {
                PathText.Text = $"Docker: {settings.DockerComposePath}";
            }
        }

        private string GetCurrentPath()
        {
            return LocalRadio.IsChecked == true ? settings.LocalBenchPath : settings.DockerComposePath;
        }

        private void ModeChanged(object sender, RoutedEventArgs e)
        {
            UpdateStatusBar();
            
            // Switch between displaying Local or Docker console
            RefreshConsoleDisplay();
            
            string mode = LocalRadio.IsChecked == true ? "LOCAL (WSL)" : "DOCKER";
            StatusText.Text = $"Viewing {mode} Console";
        }

        private void RefreshConsoleDisplay()
        {
            if (ConsoleOutput == null || ConsoleScrollViewer == null || CommandOutput == null || CommandScrollViewer == null)
                return;

            bool isLocalMode = LocalRadio.IsChecked == true;
            
            // Display the appropriate console buffers
            ConsoleOutput.Text = isLocalMode ? localConsoleBuffer.ToString() : dockerConsoleBuffer.ToString();
            CommandOutput.Text = isLocalMode ? localCommandBuffer.ToString() : dockerCommandBuffer.ToString();
            
            ConsoleScrollViewer.ScrollToEnd();
            CommandScrollViewer.ScrollToEnd();
        }

        private void LogToLocalConsole(string message)
        {
            localConsoleBuffer.AppendLine(message);
            
            // If currently viewing Local console, update display
            Dispatcher.Invoke(() =>
            {
                if (LocalRadio.IsChecked == true)  // ✅ Now safe - inside Dispatcher
                {
                    ConsoleOutput.AppendText(message + Environment.NewLine);
                    ConsoleScrollViewer.ScrollToEnd();
                }
            });
        }

        private void LogToDockerConsole(string message)
        {
            dockerConsoleBuffer.AppendLine(message);
            
            // If currently viewing Docker console, update display
            Dispatcher.Invoke(() =>
            {
        if (LocalRadio.IsChecked == false)  // ✅ Inside Dispatcher
        {
            ConsoleOutput.AppendText(message + Environment.NewLine);
            ConsoleScrollViewer.ScrollToEnd();
        }
    });
        }

        private void LogToCommandConsole(string message, bool isLocal)
        {
            if (isLocal)
            {
                localCommandBuffer.AppendLine(message);
            }
            else
            {
                dockerCommandBuffer.AppendLine(message);
            }
            
            // If currently viewing the corresponding console, update display
            Dispatcher.Invoke(() =>
            {
                bool isLocalMode = LocalRadio.IsChecked == true;
                if (isLocal == isLocalMode)
                {
                    CommandOutput.AppendText(message + Environment.NewLine);
                    CommandScrollViewer.ScrollToEnd();
                }
            });
        }

        private async void BenchStart_Click(object sender, RoutedEventArgs e)
        {
            await ExecuteBenchCommand("start");
        }

        private async void BenchStop_Click(object sender, RoutedEventArgs e)
        {
            bool isLocalMode = LocalRadio.IsChecked == true;

            if (isLocalMode && benchProcess != null && !benchProcess.HasExited)
            {
                try
                {
                    LogToCommandConsole("[LOCAL-WSL] Stopping bench process...", true);
                    
                    // Kill the entire WSL process tree
                    benchProcess.Kill(true);
                    benchProcess = null;
                    
                    // Also run pkill to ensure everything is stopped
                    var killProcess = Process.Start(new ProcessStartInfo
                    {
                        FileName = "wsl",
                        Arguments = "bash -c \"pkill -f 'honcho|bench start' || echo 'Stopped'\"",
                        UseShellExecute = false,
                        CreateNoWindow = true
                    });
                    killProcess?.WaitForExit();
                    
                    LogToCommandConsole("[LOCAL-WSL] ✓ Bench stopped successfully", true);
                    StatusText.Text = "[LOCAL-WSL] Bench stopped";
                }
                catch (Exception ex)
                {
                    LogToCommandConsole($"[LOCAL-WSL] ⚠ Error stopping: {ex.Message}", true);
                    benchProcess = null;
                }
            }
            else
            {
                // If benchProcess is null or already exited, just run the stop command
                await ExecuteBenchCommand("stop");
            }
        }

        private async void BenchRestart_Click(object sender, RoutedEventArgs e)
        {
            await ExecuteBenchCommand("restart");
        }

        private async void BenchMigrate_Click(object sender, RoutedEventArgs e)
        {
            await ExecuteBenchCommand("migrate");
        }

        private async void BenchClearCache_Click(object sender, RoutedEventArgs e)
        {
            await ExecuteBenchCommand("clear-cache");
        }

        private void ClearConsole_Click(object sender, RoutedEventArgs e)
        {
            bool isLocalMode = LocalRadio.IsChecked == true;
            
            if (isLocalMode)
            {
                localConsoleBuffer.Clear();
                localCommandBuffer.Clear();
                LogToCommandConsole("╔══════════════════════════════════════════════════════════╗", true);
                LogToCommandConsole("║  LOCAL (WSL) CONSOLE CLEARED                             ║", true);
                LogToCommandConsole("╚══════════════════════════════════════════════════════════╝", true);
                LogToCommandConsole("", true);
            }
            else
            {
                dockerConsoleBuffer.Clear();
                dockerCommandBuffer.Clear();
                LogToCommandConsole("╔══════════════════════════════════════════════════════════╗", false);
                LogToCommandConsole("║  DOCKER CONSOLE CLEARED                                  ║", false);
                LogToCommandConsole("╚══════════════════════════════════════════════════════════╝", false);
                LogToCommandConsole("", false);
            }
            
            RefreshConsoleDisplay();
        }

        private void OpenSettings_Click(object sender, RoutedEventArgs e)
        {
            var settingsWindow = new SettingsWindow(settings);
            if (settingsWindow.ShowDialog() == true)
            {
                settings = settingsWindow.Settings;
                AppSettings.Save(settings);
                UpdateStatusBar();
                LogToCommandConsole("Settings updated successfully", true);
                LogToCommandConsole("Settings updated successfully", false);
            }
        }

        private async Task ExecuteBenchCommand(string command)
        {
            bool isLocalMode = LocalRadio.IsChecked == true;
            string modePrefix = isLocalMode ? "[LOCAL-WSL]" : "[DOCKER]";
            
            StatusText.Text = $"{modePrefix} Executing: bench {command}...";
            
            // Log command execution details to command console
            LogToCommandConsole($"\n┌──────────────────────────────────────────────────────────┐", isLocalMode);
            LogToCommandConsole($"│ {modePrefix} bench {command,-40} │", isLocalMode);
            LogToCommandConsole($"└──────────────────────────────────────────────────────────┘", isLocalMode);

            try
            {
                if (isLocalMode)
                {
                    await ExecuteLocalCommand(command, isLocalMode);
                }
                else
                {
                    await ExecuteDockerCommand(command, isLocalMode);
                }

                StatusText.Text = $"{modePrefix} Completed: bench {command}";
                LogToCommandConsole($"\n{modePrefix} ✓ Command completed successfully", isLocalMode);
                LogToCommandConsole($"{modePrefix} ══════════════════════════════════════════════════════════\n", isLocalMode);
            }
            catch (Exception ex)
            {
                StatusText.Text = $"{modePrefix} Error: {ex.Message}";
                LogToCommandConsole($"\n{modePrefix} ✗ Error: {ex.Message}", isLocalMode);
                LogToCommandConsole($"{modePrefix} ══════════════════════════════════════════════════════════\n", isLocalMode);
            }
        }

        private async Task ExecuteLocalCommand(string benchCommand, bool isLocal)
        {
            // Local bench commands - special handling for start/restart
            string command = benchCommand switch
            {
                "start" => "bench start",
                // Kill all bench-related processes - use separate pkill commands
                "stop" => "pkill -f honcho; pkill -f 'bench start'; pkill -f procfile_manager; sleep 1; echo 'Stop command executed'",
                "restart" => "pkill -f honcho; pkill -f 'bench start'; sleep 2 && bench start",
                "migrate" => "bench --site all migrate",
                "clear-cache" => "bench clear-cache",
                _ => $"bench {benchCommand}"
            };

            // Use -i for interactive shell to load full environment (including yarn, nvm, etc.)
            var bashScript = $"cd {settings.LocalBenchPath} && {command}";
            
            // For start/restart: don't wait for process to exit, stream live output
            if (benchCommand == "start" || benchCommand == "restart")
            {
                await RunCommandNoWait("wsl", $"bash -i -l -c \"{bashScript}\"", "[LOCAL-WSL]", isLocal);
            }
            else if (benchCommand == "stop")
            {
                // For stop, kill the tracked process first
                if (benchProcess != null)
                {
                    try
                    {
                        if (!benchProcess.HasExited)
                        {
                            LogToCommandConsole("[LOCAL-WSL] Terminating WSL process...", isLocal);
                            benchProcess.Kill(true); // Kill the WSL launcher process tree
                        }
                        benchProcess = null;
                    }
                    catch (Exception ex)
                    {
                        LogToCommandConsole($"[LOCAL-WSL] ⚠ Error killing process: {ex.Message}", isLocal);
                        benchProcess = null;
                    }
                }
                
                // Then run the stop command to clean up any remaining processes
                await RunCommand("wsl", $"bash -i -l -c \"{bashScript}\"", "[LOCAL-WSL]", isLocal);
                
                LogToCommandConsole("[LOCAL-WSL] 💡 Verifying all processes stopped...", isLocal);
            }
            else
            {
                await RunCommand("wsl", $"bash -i -l -c \"{bashScript}\"", "[LOCAL-WSL]", isLocal);
            }
        }

        private async Task ExecuteDockerCommand(string benchCommand, bool isLocal)
        {
            // First, ensure Docker containers are running
            if (benchCommand == "start" || benchCommand == "restart")
            {
                LogToCommandConsole("[DOCKER] Ensuring Docker containers are running...", isLocal);
                var startCmd = $"echo '{settings.SudoPassword}' | sudo -S docker compose -f {settings.DockerComposePath} up -d";
                await RunCommand("wsl", $"bash -l -c \"cd ~/frappe-docker-v15 && {startCmd}\"", "[DOCKER]", isLocal);
                await Task.Delay(3000);
                LogToCommandConsole("[DOCKER] Containers ready, starting bench...", isLocal);
                
                // Start bench inside container - use cd instead of -w
                var benchStartCmd = $"echo '{settings.SudoPassword}' | sudo -S docker exec -e 'TERM=xterm-256color' {settings.DockerContainerName} bash -c 'cd /workspace/development/{settings.DockerBenchPath} && bench start'";
                await RunCommandNoWait("wsl", $"bash -l -c \"cd ~/frappe-docker-v15 && {benchStartCmd}\"", "[DOCKER]", isLocal);
                return;
            }

            if (benchCommand == "stop")
            {
                // First stop bench inside container if it's running
                if (benchProcess != null && !benchProcess.HasExited)
                {
                    try
                    {
                        benchProcess.Kill(true);
                        benchProcess = null;
                        LogToCommandConsole("[DOCKER] Bench process stopped", isLocal);
                    }
                    catch { }
                }
                
                LogToCommandConsole("[DOCKER] Stopping Docker containers in WSL...", isLocal);
                var stopCmd = $"echo '{settings.SudoPassword}' | sudo -S docker compose -f {settings.DockerComposePath} down";
                await RunCommand("wsl", $"bash -l -c \"cd ~/frappe-docker-v15 && {stopCmd}\"", "[DOCKER]", isLocal);
                return;
            }

            // For other commands - use cd instead of -w
            var dockerExecCmd = $"echo '{settings.SudoPassword}' | sudo -S docker exec -e 'TERM=xterm-256color' {settings.DockerContainerName} bash -c 'cd /workspace/development/{settings.DockerBenchPath} && bench {benchCommand}'";
            await RunCommand("wsl", $"bash -l -c \"cd ~/frappe-docker-v15 && {dockerExecCmd}\"", "[DOCKER]", isLocal);
        }

private async Task RunCommand(string fileName, string arguments, string prefix, bool isLocal)
{
    await Task.Run(() =>
    {
        try
        {
            LogToCommandConsole($"{prefix} $ {fileName} {arguments}", isLocal);

            var processInfo = new ProcessStartInfo
            {
                FileName = fileName,
                Arguments = arguments,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
            };

            using var process = new Process { StartInfo = processInfo };

            process.OutputDataReceived += (sender, e) =>
            {
                if (!string.IsNullOrEmpty(e.Data))
                {
                    // Bench output goes to main console
                    if (isLocal)
                        LogToLocalConsole(e.Data);
                    else
                        LogToDockerConsole(e.Data);
                }
            };

            process.ErrorDataReceived += (sender, e) =>
            {
                if (!string.IsNullOrEmpty(e.Data))
                {
                    // Errors go to command console with warning symbol
                    LogToCommandConsole($"{prefix} ⚠ {e.Data}", isLocal);
                }
            };

            process.Start();
            process.BeginOutputReadLine();
            process.BeginErrorReadLine();
            process.WaitForExit();

            var exitCode = process.ExitCode;
            string exitStatus = exitCode == 0 ? "✓" : "✗";
            LogToCommandConsole($"{prefix} {exitStatus} Exit code: {exitCode}", isLocal);
        }
        catch (Exception ex)
        {
            LogToCommandConsole($"{prefix} ✗ Exception: {ex.Message}", isLocal);
        }
    });
}

private async Task RunCommandNoWait(string fileName, string arguments, string prefix, bool isLocal)
{
    await Task.Run(() =>
    {
        try
        {
            LogToCommandConsole($"{prefix} $ {fileName} {arguments}", isLocal);
            LogToCommandConsole($"{prefix} 🔴 Streaming live output...", isLocal);

            var processInfo = new ProcessStartInfo
            {
                FileName = fileName,
                Arguments = arguments,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
            };

            benchProcess = new Process { StartInfo = processInfo };

            benchProcess.OutputDataReceived += (sender, e) =>
            {
                if (!string.IsNullOrEmpty(e.Data))
                {
                    if (isLocal)
                        LogToLocalConsole(e.Data);
                    else
                        LogToDockerConsole(e.Data);
                }
            };

            benchProcess.ErrorDataReceived += (sender, e) =>
            {
                if (!string.IsNullOrEmpty(e.Data))
                {
                    LogToCommandConsole($"{prefix} ⚠ {e.Data}", isLocal);
                }
            };

            benchProcess.Start();
            benchProcess.BeginOutputReadLine();
            benchProcess.BeginErrorReadLine();

            LogToCommandConsole($"{prefix} ✓ Process started (PID: {benchProcess.Id})", isLocal);
            LogToCommandConsole($"{prefix} 💡 Streaming output. Press Stop to terminate.", isLocal);
            
            // IMPORTANT: Wait for the process to exit (but don't block the UI)
            // This keeps the method alive and the event handlers active
            benchProcess.WaitForExit();
            
            // Process exited
            LogToCommandConsole($"{prefix} ⚠ Process exited with code: {benchProcess.ExitCode}", isLocal);
        }
        catch (Exception ex)
        {
            LogToCommandConsole($"{prefix} ✗ Exception: {ex.Message}", isLocal);
        }
    });
}

private void LogToConsole(string message)
{
    if (ConsoleOutput == null || ConsoleScrollViewer == null)
        return;

    ConsoleOutput.AppendText(message + Environment.NewLine);
    ConsoleScrollViewer.ScrollToEnd();
}
    }
}