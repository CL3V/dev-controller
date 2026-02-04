using System.Diagnostics;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace WpfApp1
{
    /// <summary>
    /// Interaction logic for MainWindow.xaml
    /// </summary>
    public partial class MainWindow : Window
    {
        private AppSettings settings = new AppSettings();
        private Process? benchProcess;
        private Process? terminalProcess;
        
        // Separate console buffers for Docker and Local modes with capacity limits
        private readonly StringBuilder localConsoleBuffer = new(capacity: 32768);
        private readonly StringBuilder dockerConsoleBuffer = new(capacity: 32768);
        private readonly StringBuilder localCommandBuffer = new(capacity: 16384);
        private readonly StringBuilder dockerCommandBuffer = new(capacity: 16384);
        
        // Buffer size limits to prevent memory issues
        private const int MaxBufferSize = 100000;
        
        // Throttle UI updates for better performance
        private DateTime _lastConsoleUpdate = DateTime.MinValue;
        private DateTime _lastCommandUpdate = DateTime.MinValue;
        private readonly TimeSpan _updateThrottle = TimeSpan.FromMilliseconds(50);
        private bool _consolePendingUpdate;
        private bool _commandPendingUpdate;
        
        // Track current working directory for terminal
        private string _localCurrentDir = "";
        private string _dockerCurrentDir = "";
        
        // Search functionality
        private List<int> _searchMatches = new();
        private int _currentSearchIndex = -1;
        private string _lastSearchText = "";

        public MainWindow()
        {
            InitializeComponent();
            
            // Wire up event handlers after InitializeComponent
            LocalRadio.Checked += ModeChanged;
            DockerRadio.Checked += ModeChanged;
            
            LoadSettings();
            UpdateStatusBar();
            
            // Initialize current directories from settings
            _localCurrentDir = settings.LocalBenchPath;
            _dockerCurrentDir = settings.DockerBenchPath;
            
            // Load notes
            NotesTextBox.Text = settings.Notes;
            UpdateNotesCharCount();
            
            // Defer status checks to avoid blocking startup
            Dispatcher.BeginInvoke(DispatcherPriority.Background, InitializeStatusChecksAsync);
        }
        
        private async void InitializeStatusChecksAsync()
        {
            // Run status checks on background thread
            var (wslAvailable, dockerAvailable) = await Task.Run(() => (CheckWSL(), CheckDocker()));
            
            LogToCommandConsole("Frappe Bench Controller Started", true);
            LogToCommandConsole($"WSL Available: {wslAvailable}", true);
            LogToCommandConsole($"Docker Available: {dockerAvailable}\n", true);
            
            LogToCommandConsole("Frappe Bench Controller Started", false);
            LogToCommandConsole($"Docker Available: {dockerAvailable}\n", false);
            
            
            RefreshConsoleDisplay();
        }
        
        #region Notes Functionality
        
        
        private System.Windows.Threading.DispatcherTimer? _notesSaveTimer;
        
        private void NotesToggle_Checked(object sender, RoutedEventArgs e)
        {
            // Uncheck Files if checked
            if (FilesToggle.IsChecked == true)
            {
                FilesToggle.IsChecked = false;
            }
            
            // Show notes panel, hide console area
            ConsoleArea.Visibility = Visibility.Collapsed;
            FilesPanel.Visibility = Visibility.Collapsed;
            NotesPanel.Visibility = Visibility.Visible;
            QuickActionsPanel.Visibility = Visibility.Collapsed;
            ClearLogsButton.Visibility = Visibility.Collapsed;
            StatusText.Text = "📝 Notes";
            PathText.Text = "Your personal notepad - auto-saves on changes";
        }
        
        private void NotesToggle_Unchecked(object sender, RoutedEventArgs e)
        {
            // Hide notes panel, show console area
            NotesPanel.Visibility = Visibility.Collapsed;
            ConsoleArea.Visibility = Visibility.Visible;
            QuickActionsPanel.Visibility = Visibility.Visible;
            ClearLogsButton.Visibility = Visibility.Visible;
            StatusText.Text = "Ready";
            UpdateStatusBar();
            
            // Save notes when closing
            SaveNotes();
        }
        
        private void NotesTextBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            UpdateNotesCharCount();
            
            // Debounced auto-save (save 1 second after last change)
            if (_notesSaveTimer == null)
            {
                _notesSaveTimer = new System.Windows.Threading.DispatcherTimer();
                _notesSaveTimer.Interval = TimeSpan.FromSeconds(1);
                _notesSaveTimer.Tick += (s, args) =>
                {
                    _notesSaveTimer.Stop();
                    SaveNotes();
                };
            }
            
            _notesSaveTimer.Stop();
            _notesSaveTimer.Start();
        }
        
        private void UpdateNotesCharCount()
        {
            if (NotesCharCount != null && NotesTextBox != null)
            {
                int chars = NotesTextBox.Text?.Length ?? 0;
                int lines = NotesTextBox.Text?.Split('\n').Length ?? 0;
                NotesCharCount.Text = $"{chars} chars, {lines} lines";
            }
        }
        
        private void SaveNotes()
        {
            settings.Notes = NotesTextBox.Text ?? "";
            AppSettings.Save(settings);
        }
        
        // Notes Search
        private List<int> _notesSearchMatches = new();
        private int _currentNotesSearchIndex = -1;
        
        private void NotesSearchBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            PerformNotesSearch();
        }
        
        private void NotesSearchBox_KeyDown(object sender, System.Windows.Input.KeyEventArgs e)
        {
            if (e.Key == System.Windows.Input.Key.Enter)
            {
                if (_notesSearchMatches.Count == 0 && !string.IsNullOrWhiteSpace(NotesSearchBox.Text))
                {
                    PerformNotesSearch();
                }
                else if (System.Windows.Input.Keyboard.Modifiers == System.Windows.Input.ModifierKeys.Shift)
                {
                    NavigateToNotesSearchPrev();
                }
                else
                {
                    NavigateToNotesSearchNext();
                }
                e.Handled = true;
            }
            else if (e.Key == System.Windows.Input.Key.Escape)
            {
                NotesSearchBox.Text = "";
                ClearNotesSearch();
                e.Handled = true;
            }
        }
        
        private void PerformNotesSearch()
        {
            string searchText = NotesSearchBox.Text?.Trim() ?? "";
            
            if (string.IsNullOrEmpty(searchText))
            {
                ClearNotesSearch();
                return;
            }
            
            string notesText = NotesTextBox.Text ?? "";
            _notesSearchMatches.Clear();
            _currentNotesSearchIndex = -1;
            
            int index = 0;
            string lowerText = notesText.ToLower();
            string lowerSearch = searchText.ToLower();
            
            while ((index = lowerText.IndexOf(lowerSearch, index)) != -1)
            {
                _notesSearchMatches.Add(index);
                index += lowerSearch.Length;
            }
            
            UpdateNotesSearchResultsDisplay();
            
            if (_notesSearchMatches.Count > 0)
            {
                _currentNotesSearchIndex = 0;
                NavigateToNotesSearchMatch(searchText.Length);
            }
        }
        
        private void NotesSearchNext_Click(object sender, RoutedEventArgs e)
        {
            NavigateToNotesSearchNext();
        }
        
        private void NotesSearchPrev_Click(object sender, RoutedEventArgs e)
        {
            NavigateToNotesSearchPrev();
        }
        
        private void NavigateToNotesSearchNext()
        {
            if (_notesSearchMatches.Count == 0) return;
            
            _currentNotesSearchIndex = (_currentNotesSearchIndex + 1) % _notesSearchMatches.Count;
            NavigateToNotesSearchMatch(NotesSearchBox.Text.Length);
            UpdateNotesSearchResultsDisplay();
        }
        
        private void NavigateToNotesSearchPrev()
        {
            if (_notesSearchMatches.Count == 0) return;
            
            _currentNotesSearchIndex = _currentNotesSearchIndex - 1;
            if (_currentNotesSearchIndex < 0) _currentNotesSearchIndex = _notesSearchMatches.Count - 1;
            NavigateToNotesSearchMatch(NotesSearchBox.Text.Length);
            UpdateNotesSearchResultsDisplay();
        }
        
        private void NavigateToNotesSearchMatch(int length)
        {
            if (_currentNotesSearchIndex < 0 || _currentNotesSearchIndex >= _notesSearchMatches.Count)
                return;
                
            int matchIndex = _notesSearchMatches[_currentNotesSearchIndex];
            
            NotesTextBox.Focus();
            NotesTextBox.Select(matchIndex, length);
            
            try
            {
                var rect = NotesTextBox.GetRectFromCharacterIndex(matchIndex);
                NotesScrollViewer.ScrollToVerticalOffset(NotesScrollViewer.VerticalOffset + rect.Top - NotesScrollViewer.ActualHeight / 2);
            }
            catch { }
            
            Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Input, () =>
            {
                NotesSearchBox.Focus();
                NotesSearchBox.CaretIndex = NotesSearchBox.Text.Length;
            });
        }
        
        private void UpdateNotesSearchResultsDisplay()
        {
            if (_notesSearchMatches.Count == 0)
            {
                NotesSearchResultsCount.Text = string.IsNullOrEmpty(NotesSearchBox.Text) ? "" : "0";
                NotesSearchResultsCount.Foreground = new System.Windows.Media.SolidColorBrush(
                    (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString("#F85149"));
            }
            else
            {
                NotesSearchResultsCount.Text = $"{_currentNotesSearchIndex + 1}/{_notesSearchMatches.Count}";
                NotesSearchResultsCount.Foreground = new System.Windows.Media.SolidColorBrush(
                    (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString("#3FB950"));
            }
        }
        
        private void ClearNotesSearch()
        {
            _notesSearchMatches.Clear();
            _currentNotesSearchIndex = -1;
            NotesSearchResultsCount.Text = "";
            
            if (NotesTextBox != null)
            {
                NotesTextBox.Select(0, 0);
            }
        }
        
        #endregion
        
        #region Files Manager (Saved Files)
        
        private class FileItem
        {
            public string Icon { get; set; } = "";
            public string Name { get; set; } = "";
            public string FullPath { get; set; } = "";
            public bool IsFolder { get; set; }
        }
        
        private void FilesToggle_Checked(object sender, RoutedEventArgs e)
        {
            // Uncheck Notes if checked
            if (NotesToggle.IsChecked == true)
            {
                NotesToggle.IsChecked = false;
            }
            
            // Show files panel, hide console area
            ConsoleArea.Visibility = Visibility.Collapsed;
            NotesPanel.Visibility = Visibility.Collapsed;
            FilesPanel.Visibility = Visibility.Visible;
            QuickActionsPanel.Visibility = Visibility.Collapsed;
            ClearLogsButton.Visibility = Visibility.Collapsed;
            StatusText.Text = "📁 Saved Files";
            PathText.Text = $"Saved to: {AppSettings.GetSettingsFilePath()}";
            
            // Ensure SavedFiles is initialized
            settings.SavedFiles ??= new List<string>();
            
            // Load saved files
            RefreshSavedFilesList();
        }
        
        private void FilesToggle_Unchecked(object sender, RoutedEventArgs e)
        {
            // Hide files panel, show console area
            FilesPanel.Visibility = Visibility.Collapsed;
            ConsoleArea.Visibility = Visibility.Visible;
            QuickActionsPanel.Visibility = Visibility.Visible;
            ClearLogsButton.Visibility = Visibility.Visible;
            StatusText.Text = "Ready";
            UpdateStatusBar();
        }
        
        private void RefreshSavedFilesList()
        {
            var items = new List<FileItem>();
            
            // Ensure SavedFiles is not null
            settings.SavedFiles ??= new List<string>();
            
            foreach (var path in settings.SavedFiles)
            {
                string name = System.IO.Path.GetFileName(path.TrimEnd('/'));
                if (string.IsNullOrEmpty(name)) name = path;
                
                // Check if it's a folder (ends with / or has no extension and common folder names)
                bool isFolder = path.EndsWith("/") || 
                               (!path.Contains(".") && !path.EndsWith("~")) ||
                               name == "apps" || name == "sites" || name == "config" ||
                               name == "src" || name == "frontend" || name == "node_modules";
                
                items.Add(new FileItem
                {
                    Icon = isFolder ? "📁" : GetFileIcon(name),
                    Name = name,
                    FullPath = path,
                    IsFolder = isFolder
                });
            }
            
            FilesListBox.ItemsSource = items;
            FilesCount.Text = $"{items.Count} items";
            
            // Show/hide empty state
            FilesEmptyState.Visibility = items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            FilesListBox.Visibility = items.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        }
        
        private string GetFileIcon(string name)
        {
            string ext = System.IO.Path.GetExtension(name).ToLower();
            return ext switch
            {
                ".py" => "🐍",
                ".js" => "📜",
                ".ts" => "📘",
                ".json" => "📋",
                ".html" => "🌐",
                ".css" => "🎨",
                ".scss" or ".sass" => "🎨",
                ".vue" => "💚",
                ".md" => "📝",
                ".txt" => "📄",
                ".yml" or ".yaml" => "⚙",
                ".xml" => "📰",
                ".sh" => "⚡",
                ".sql" => "🗃",
                ".jpg" or ".jpeg" or ".png" or ".gif" or ".svg" or ".ico" => "🖼",
                ".pdf" => "📕",
                ".zip" or ".tar" or ".gz" or ".rar" => "📦",
                ".log" => "📋",
                ".env" => "🔐",
                ".gitignore" or ".git" => "🔧",
                _ => "📄"
            };
        }
        
        private void FilesAdd_Click(object sender, RoutedEventArgs e)
        {
            AddFileFromPathBox();
        }
        
        private void FilesPathBox_KeyDown(object sender, System.Windows.Input.KeyEventArgs e)
        {
            if (e.Key == System.Windows.Input.Key.Enter)
            {
                AddFileFromPathBox();
                e.Handled = true;
            }
        }
        
        private void AddFileFromPathBox()
        {
            string path = FilesPathBox.Text?.Trim() ?? "";
            if (string.IsNullOrEmpty(path))
            {
                StatusText.Text = "⚠ Enter a path first";
                return;
            }
            
            // Ensure SavedFiles is initialized
            settings.SavedFiles ??= new List<string>();
            
            // Don't add duplicates
            if (settings.SavedFiles.Contains(path))
            {
                StatusText.Text = "⚠ Already in list";
                return;
            }
            
            // Add the path
            settings.SavedFiles.Add(path);
            AppSettings.Save(settings);
            
            FilesPathBox.Text = "";
            RefreshSavedFilesList();
            
            string name = System.IO.Path.GetFileName(path.TrimEnd('/'));
            if (string.IsNullOrEmpty(name)) name = path;
            StatusText.Text = $"✓ Added: {name}";
        }
        
        private void FileRemove_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button btn && btn.Tag is string path)
            {
                settings.SavedFiles.Remove(path);
                AppSettings.Save(settings);
                RefreshSavedFilesList();
                
                string name = System.IO.Path.GetFileName(path.TrimEnd('/'));
                if (string.IsNullOrEmpty(name)) name = path;
                StatusText.Text = $"✓ Removed: {name}";
            }
        }
        
        private void FileOpen_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button btn && btn.Tag is string path)
            {
                OpenFileInEditor(path);
            }
        }
        
        private void FilesListBox_MouseDoubleClick(object sender, System.Windows.Input.MouseButtonEventArgs e)
        {
            if (FilesListBox.SelectedItem is FileItem item)
            {
                OpenFileInEditor(item.FullPath);
            }
        }
        
        private void FilesListBox_KeyDown(object sender, System.Windows.Input.KeyEventArgs e)
        {
            if (e.Key == System.Windows.Input.Key.Enter)
            {
                if (FilesListBox.SelectedItem is FileItem item)
                {
                    OpenFileInEditor(item.FullPath);
                }
                e.Handled = true;
            }
            else if (e.Key == System.Windows.Input.Key.Delete)
            {
                if (FilesListBox.SelectedItem is FileItem item)
                {
                    settings.SavedFiles.Remove(item.FullPath);
                    AppSettings.Save(settings);
                    RefreshSavedFilesList();
                }
                e.Handled = true;
            }
        }
        
        private async void OpenFileInEditor(string filePath)
        {
            try
            {
                StatusText.Text = $"Opening {System.IO.Path.GetFileName(filePath)}...";
                
                // Open with VS Code
                await Task.Run(() =>
                {
                    var processInfo = new ProcessStartInfo
                    {
                        FileName = "wsl",
                        Arguments = $"bash -c \"code '{filePath}' 2>/dev/null || xdg-open '{filePath}' 2>/dev/null || echo 'Cannot open file'\"",
                        UseShellExecute = false,
                        CreateNoWindow = true,
                    };
                    
                    using var process = new Process { StartInfo = processInfo };
                    process.Start();
                    process.WaitForExit();
                });
                
                StatusText.Text = "📁 Saved Files";
            }
            catch (Exception ex)
            {
                StatusText.Text = $"Error: {ex.Message}";
            }
        }
        
        #endregion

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
        
        private void StopProcess_Click(object sender, RoutedEventArgs e)
        {
            StopCurrentProcess();
        }
        
        private void StopCurrentProcess()
        {
            bool isLocal = LocalRadio.IsChecked == true;
            
            try
            {
                // Kill the terminal process
                var termProc = terminalProcess;
                if (termProc != null)
                {
                    try
                    {
                        if (!termProc.HasExited)
                        {
                            LogToCommandConsole("\n^C", isLocal);
                            LogToCommandConsole("⏹ Process terminated by user", isLocal);
                            
                            // Kill the process tree
                            try
                            {
                                termProc.Kill(entireProcessTree: true);
                            }
                            catch
                            {
                                try { termProc.Kill(); } catch { }
                            }
                        }
                    }
                    catch (InvalidOperationException) { /* Process already exited */ }
                    catch (Exception) { /* Ignore other errors */ }
                    
                    try { termProc.Dispose(); } catch { }
                    terminalProcess = null;
                    
                    Dispatcher.BeginInvoke(() => StatusText.Text = "Process stopped");
                }
                
                // Also try to kill any running bench process
                var benchProc = benchProcess;
                if (benchProc != null)
                {
                    try
                    {
                        if (!benchProc.HasExited)
                        {
                            try
                            {
                                benchProc.Kill(entireProcessTree: true);
                            }
                            catch
                            {
                                try { benchProc.Kill(); } catch { }
                            }
                        }
                    }
                    catch (InvalidOperationException) { /* Process already exited */ }
                    catch (Exception) { /* Ignore other errors */ }
                    
                    try { benchProc.Dispose(); } catch { }
                    benchProcess = null;
                }
                
                Dispatcher.BeginInvoke(() => StopProcessButton.Visibility = Visibility.Collapsed);
            }
            catch (Exception ex)
            {
                Dispatcher.BeginInvoke(() =>
                {
                    LogToCommandConsole($"✗ Failed to stop process: {ex.Message}", isLocal);
                    StopProcessButton.Visibility = Visibility.Collapsed;
                });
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
            
            UpdateTerminalPrompt();
        }
        
        private void UpdateTerminalPrompt()
        {
            if (TerminalEnvLabel == null || TerminalPathLabel == null)
                return;
                
            if (LocalRadio.IsChecked == true)
            {
                TerminalEnvLabel.Text = "wsl";
                TerminalPathLabel.Text = _localCurrentDir;
            }
            else
            {
                TerminalEnvLabel.Text = "docker";
                TerminalPathLabel.Text = _dockerCurrentDir;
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
            
            // Clear search when switching modes
            ClearSearch();
        }
        
        #region Search Functionality
        
        private void SearchBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            // Perform search without stealing focus
            PerformSearch();
        }
        
        private void SearchBox_KeyDown(object sender, System.Windows.Input.KeyEventArgs e)
        {
            if (e.Key == System.Windows.Input.Key.Enter)
            {
                // If no search performed yet, perform search first
                if (_searchMatches.Count == 0 && !string.IsNullOrWhiteSpace(SearchBox.Text))
                {
                    PerformSearch();
                }
                else if (System.Windows.Input.Keyboard.Modifiers == System.Windows.Input.ModifierKeys.Shift)
                {
                    NavigateToPrevMatch();
                }
                else
                {
                    NavigateToNextMatch();
                }
                e.Handled = true;
            }
            else if (e.Key == System.Windows.Input.Key.Escape)
            {
                SearchBox.Text = "";
                ClearSearch();
                e.Handled = true;
            }
        }
        
        private void PerformSearch()
        {
            string searchText = SearchBox.Text?.Trim() ?? "";
            
            if (string.IsNullOrEmpty(searchText))
            {
                ClearSearch();
                return;
            }
            
            string consoleText = ConsoleOutput.Text;
            _searchMatches.Clear();
            _currentSearchIndex = -1;
            
            // Find all occurrences (case-insensitive)
            int index = 0;
            string lowerText = consoleText.ToLower();
            string lowerSearch = searchText.ToLower();
            
            while ((index = lowerText.IndexOf(lowerSearch, index)) != -1)
            {
                _searchMatches.Add(index);
                index += lowerSearch.Length;
            }
            
            UpdateSearchResultsDisplay();
            
            // Auto-navigate to first result
            if (_searchMatches.Count > 0)
            {
                _currentSearchIndex = 0;
                NavigateToCurrentMatch(searchText.Length);
            }
        }
        
        private void SearchNext_Click(object sender, RoutedEventArgs e)
        {
            NavigateToNextMatch();
        }
        
        private void SearchPrev_Click(object sender, RoutedEventArgs e)
        {
            NavigateToPrevMatch();
        }
        
        private void NavigateToNextMatch()
        {
            if (_searchMatches.Count == 0) return;
            
            _currentSearchIndex = (_currentSearchIndex + 1) % _searchMatches.Count;
            NavigateToCurrentMatch(SearchBox.Text.Length);
            UpdateSearchResultsDisplay();
        }
        
        private void NavigateToPrevMatch()
        {
            if (_searchMatches.Count == 0) return;
            
            _currentSearchIndex = _currentSearchIndex - 1;
            if (_currentSearchIndex < 0) _currentSearchIndex = _searchMatches.Count - 1;
            NavigateToCurrentMatch(SearchBox.Text.Length);
            UpdateSearchResultsDisplay();
        }
        
        private void NavigateToCurrentMatch(int length)
        {
            if (_currentSearchIndex < 0 || _currentSearchIndex >= _searchMatches.Count)
                return;
                
            int matchIndex = _searchMatches[_currentSearchIndex];
            
            // Focus console briefly to ensure selection is visible, then return focus to search box
            ConsoleOutput.Focus();
            ConsoleOutput.Select(matchIndex, length);
            
            // Scroll to make selection visible
            try
            {
                var rect = ConsoleOutput.GetRectFromCharacterIndex(matchIndex);
                ConsoleScrollViewer.ScrollToVerticalOffset(ConsoleScrollViewer.VerticalOffset + rect.Top - ConsoleScrollViewer.ActualHeight / 2);
            }
            catch { /* Ignore scroll errors */ }
            
            // Return focus to search box so user can keep pressing Enter
            Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Input, () =>
            {
                SearchBox.Focus();
                SearchBox.CaretIndex = SearchBox.Text.Length;
            });
        }
        
        private void UpdateSearchResultsDisplay()
        {
            if (_searchMatches.Count == 0)
            {
                SearchResultsCount.Text = string.IsNullOrEmpty(SearchBox.Text) ? "" : "0";
                SearchResultsCount.Foreground = new System.Windows.Media.SolidColorBrush(
                    (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString("#F85149"));
            }
            else
            {
                SearchResultsCount.Text = $"{_currentSearchIndex + 1}/{_searchMatches.Count}";
                SearchResultsCount.Foreground = new System.Windows.Media.SolidColorBrush(
                    (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString("#3FB950"));
            }
        }
        
        private void ClearSearch()
        {
            _searchMatches.Clear();
            _currentSearchIndex = -1;
            SearchResultsCount.Text = "";
            
            // Clear selection
            if (ConsoleOutput != null)
            {
                ConsoleOutput.Select(0, 0);
            }
        }
        
        #endregion

        private void LogToLocalConsole(string message)
        {
            // Trim buffer if too large
            if (localConsoleBuffer.Length > MaxBufferSize)
                localConsoleBuffer.Remove(0, localConsoleBuffer.Length / 2);
            
            localConsoleBuffer.AppendLine(message);
            
            // Throttled UI update using BeginInvoke (non-blocking)
            if (DateTime.Now - _lastConsoleUpdate < _updateThrottle)
            {
                if (!_consolePendingUpdate)
                {
                    _consolePendingUpdate = true;
                    Dispatcher.BeginInvoke(DispatcherPriority.Background, () =>
                    {
                        _consolePendingUpdate = false;
                        if (LocalRadio.IsChecked == true)
                            RefreshConsoleOutputOnly();
                    });
                }
                return;
            }
            
            _lastConsoleUpdate = DateTime.Now;
            Dispatcher.BeginInvoke(DispatcherPriority.Normal, () =>
            {
                if (LocalRadio.IsChecked == true)
                {
                    ConsoleOutput.AppendText(message + Environment.NewLine);
                    ConsoleScrollViewer.ScrollToEnd();
                }
            });
        }

        private void LogToDockerConsole(string message)
        {
            // Trim buffer if too large
            if (dockerConsoleBuffer.Length > MaxBufferSize)
                dockerConsoleBuffer.Remove(0, dockerConsoleBuffer.Length / 2);
            
            dockerConsoleBuffer.AppendLine(message);
            
            // Throttled UI update
            if (DateTime.Now - _lastConsoleUpdate < _updateThrottle)
            {
                if (!_consolePendingUpdate)
                {
                    _consolePendingUpdate = true;
                    Dispatcher.BeginInvoke(DispatcherPriority.Background, () =>
                    {
                        _consolePendingUpdate = false;
                        if (LocalRadio.IsChecked == false)
                            RefreshConsoleOutputOnly();
                    });
                }
                return;
            }
            
            _lastConsoleUpdate = DateTime.Now;
            Dispatcher.BeginInvoke(DispatcherPriority.Normal, () =>
            {
                if (LocalRadio.IsChecked == false)
                {
                    ConsoleOutput.AppendText(message + Environment.NewLine);
                    ConsoleScrollViewer.ScrollToEnd();
                }
            });
        }

        private void LogToCommandConsole(string message, bool isLocal)
        {
            var buffer = isLocal ? localCommandBuffer : dockerCommandBuffer;
            
            // Trim buffer if too large
            if (buffer.Length > MaxBufferSize)
                buffer.Remove(0, buffer.Length / 2);
            
            buffer.AppendLine(message);
            
            // Throttled UI update
            if (DateTime.Now - _lastCommandUpdate < _updateThrottle)
            {
                if (!_commandPendingUpdate)
                {
                    _commandPendingUpdate = true;
                    Dispatcher.BeginInvoke(DispatcherPriority.Background, () =>
                    {
                        _commandPendingUpdate = false;
                        bool isLocalMode = LocalRadio.IsChecked == true;
                        if (isLocal == isLocalMode)
                            RefreshCommandOutputOnly();
                    });
                }
                return;
            }
            
            _lastCommandUpdate = DateTime.Now;
            Dispatcher.BeginInvoke(DispatcherPriority.Normal, () =>
            {
                bool isLocalMode = LocalRadio.IsChecked == true;
                if (isLocal == isLocalMode)
                {
                    CommandOutput.AppendText(message + Environment.NewLine);
                    CommandScrollViewer.ScrollToEnd();
                }
            });
        }
        
        private void RefreshConsoleOutputOnly()
        {
            if (ConsoleOutput == null || ConsoleScrollViewer == null) return;
            bool isLocalMode = LocalRadio.IsChecked == true;
            ConsoleOutput.Text = isLocalMode ? localConsoleBuffer.ToString() : dockerConsoleBuffer.ToString();
            ConsoleScrollViewer.ScrollToEnd();
        }
        
        private void RefreshCommandOutputOnly()
        {
            if (CommandOutput == null || CommandScrollViewer == null) return;
            bool isLocalMode = LocalRadio.IsChecked == true;
            CommandOutput.Text = isLocalMode ? localCommandBuffer.ToString() : dockerCommandBuffer.ToString();
            CommandScrollViewer.ScrollToEnd();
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

        private async void BenchBuild_Click(object sender, RoutedEventArgs e)
        {
            await ExecuteBenchCommand("build");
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

        private bool _isCommandSectionCollapsed = false;
        private GridLength _savedCommandRowHeight = new GridLength(1, GridUnitType.Star);

        private void ToggleCommandSection_Click(object sender, RoutedEventArgs e)
        {
            var grid = CommandSection.Parent as Grid;
            if (grid == null) return;

            var rowDef = grid.RowDefinitions[3]; // CommandSection row

            if (_isCommandSectionCollapsed)
            {
                // Expand
                rowDef.Height = _savedCommandRowHeight;
                rowDef.MinHeight = 100;
                CommandOutputBorder.Visibility = Visibility.Visible;
                CommandInputBorder.Visibility = Visibility.Visible;
                ToggleCommandIcon.Text = "▼";
            }
            else
            {
                // Collapse - save current height
                _savedCommandRowHeight = rowDef.Height;
                rowDef.Height = GridLength.Auto;
                rowDef.MinHeight = 0;
                CommandOutputBorder.Visibility = Visibility.Collapsed;
                CommandInputBorder.Visibility = Visibility.Collapsed;
                ToggleCommandIcon.Text = "▲";
            }

            _isCommandSectionCollapsed = !_isCommandSectionCollapsed;
        }

        private void CommandInput_KeyDown(object sender, System.Windows.Input.KeyEventArgs e)
        {
            if (e.Key == System.Windows.Input.Key.Enter)
            {
                ExecuteCustomCommand();
                e.Handled = true;
            }
            else if (e.Key == System.Windows.Input.Key.C && 
                     System.Windows.Input.Keyboard.Modifiers == System.Windows.Input.ModifierKeys.Control)
            {
                // Ctrl+C - stop running process
                StopCurrentProcess();
                e.Handled = true;
            }
        }

        private void ExecuteCommand_Click(object sender, RoutedEventArgs e)
        {
            ExecuteCustomCommand();
        }

        private async void ExecuteCustomCommand()
        {
            string command = CommandInput.Text?.Trim() ?? string.Empty;
            if (string.IsNullOrEmpty(command))
                return;

            CommandInput.Text = "";
            bool isLocalMode = LocalRadio.IsChecked == true;
            string envLabel = isLocalMode ? "wsl" : "docker";
            string currentDir = isLocalMode ? _localCurrentDir : _dockerCurrentDir;

            // Log the command with full prompt to Terminal
            LogToCommandConsole($"\n{envLabel}:{currentDir} $ {command}", isLocalMode);
            StatusText.Text = $"Running: {command}";

            try
            {
                if (isLocalMode)
                {
                    // Execute in WSL with current directory tracking
                    // Run the command then get pwd to track directory changes
                    await RunTerminalCommandWithDirTracking(command, isLocalMode);
                }
                else
                {
                    // Execute in Docker container
                    var dockerCmd = $"echo '{settings.SudoPassword}' | sudo -S docker exec {settings.DockerContainerName} bash -c 'cd {_dockerCurrentDir} && {command} && pwd'";
                    var newDir = await RunTerminalCommandGetPwd("wsl", $"bash -l -c \"{dockerCmd}\"", isLocalMode);
                    if (!string.IsNullOrEmpty(newDir))
                    {
                        _dockerCurrentDir = newDir;
                        Dispatcher.BeginInvoke(UpdateTerminalPrompt);
                    }
                }

                StatusText.Text = "Ready";
            }
            catch (Exception ex)
            {
                LogToCommandConsole($"✗ Error: {ex.Message}", isLocalMode);
                StatusText.Text = "Error";
            }
        }
        
        private async Task RunTerminalCommandWithDirTracking(string command, bool isLocal)
        {
            // Run the command, then get the current directory with pwd
            string combinedCommand = $"cd {_localCurrentDir} && {command}; echo '___PWD___'; pwd";
            
            string? newDir = null;
            bool capturePwd = false;
            
            // Show stop button
            Dispatcher.BeginInvoke(() => StopProcessButton.Visibility = Visibility.Visible);
            
            await Task.Run(() =>
            {
                try
                {
                    var processInfo = new ProcessStartInfo
                    {
                        FileName = "wsl",
                        Arguments = $"bash -i -l -c \"{combinedCommand}\"",
                        RedirectStandardOutput = true,
                        RedirectStandardError = true,
                        UseShellExecute = false,
                        CreateNoWindow = true,
                    };

                    terminalProcess = new Process { StartInfo = processInfo };

                    terminalProcess.OutputDataReceived += (sender, e) =>
                    {
                        if (!string.IsNullOrEmpty(e.Data))
                        {
                            if (e.Data == "___PWD___")
                            {
                                capturePwd = true;
                            }
                            else if (capturePwd)
                            {
                                newDir = e.Data.Trim();
                                capturePwd = false;
                            }
                            else
                            {
                                LogToCommandConsole(e.Data, isLocal);
                            }
                        }
                    };

                    terminalProcess.ErrorDataReceived += (sender, e) =>
                    {
                        if (!string.IsNullOrEmpty(e.Data))
                        {
                            LogToCommandConsole($"⚠ {e.Data}", isLocal);
                        }
                    };

                    terminalProcess.Start();
                    terminalProcess.BeginOutputReadLine();
                    terminalProcess.BeginErrorReadLine();
                    terminalProcess.WaitForExit();
                    
                    terminalProcess.Dispose();
                    terminalProcess = null;
                }
                catch (Exception ex)
                {
                    LogToCommandConsole($"✗ Exception: {ex.Message}", isLocal);
                    terminalProcess = null;
                }
            });
            
            // Hide stop button
            Dispatcher.BeginInvoke(() => StopProcessButton.Visibility = Visibility.Collapsed);
            
            // Update the tracked directory
            if (!string.IsNullOrEmpty(newDir))
            {
                _localCurrentDir = newDir;
                Dispatcher.BeginInvoke(UpdateTerminalPrompt);
            }
        }
        
        private async Task<string?> RunTerminalCommandGetPwd(string fileName, string arguments, bool isLocal)
        {
            string? lastLine = null;
            
            await Task.Run(() =>
            {
                try
                {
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
                            lastLine = e.Data;
                            LogToCommandConsole(e.Data, isLocal);
                        }
                    };

                    process.ErrorDataReceived += (sender, e) =>
                    {
                        if (!string.IsNullOrEmpty(e.Data))
                        {
                            LogToCommandConsole($"⚠ {e.Data}", isLocal);
                        }
                    };

                    process.Start();
                    process.BeginOutputReadLine();
                    process.BeginErrorReadLine();
                    process.WaitForExit();
                }
                catch (Exception ex)
                {
                    LogToCommandConsole($"✗ Exception: {ex.Message}", isLocal);
                }
            });
            
            return lastLine;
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
                LogToCommandConsole("[DOCKER] Containers ready, checking redis-server...", isLocal);
                
                // Check and install redis-server if not present
                LogToCommandConsole("[DOCKER] Installing redis-server (if not already installed)...", isLocal);
                var installRedisCmd = $"echo '{settings.SudoPassword}' | sudo -S docker exec -u root {settings.DockerContainerName} bash -c 'apt update && apt install -y redis-server'";
                await RunCommand("wsl", $"bash -l -c \"cd ~/frappe-docker-v15 && {installRedisCmd}\"", "[DOCKER]", isLocal);
                
                LogToCommandConsole("[DOCKER] Starting bench...", isLocal);
                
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
        Process? localProcess = null;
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

            localProcess = new Process { StartInfo = processInfo };
            benchProcess = localProcess; // Store reference for Stop button

            localProcess.OutputDataReceived += (sender, e) =>
            {
                if (!string.IsNullOrEmpty(e.Data))
                {
                    if (isLocal)
                        LogToLocalConsole(e.Data);
                    else
                        LogToDockerConsole(e.Data);
                }
            };

            localProcess.ErrorDataReceived += (sender, e) =>
            {
                if (!string.IsNullOrEmpty(e.Data))
                {
                    LogToCommandConsole($"{prefix} ⚠ {e.Data}", isLocal);
                }
            };

            localProcess.Start();
            localProcess.BeginOutputReadLine();
            localProcess.BeginErrorReadLine();

            LogToCommandConsole($"{prefix} ✓ Process started (PID: {localProcess.Id})", isLocal);
            LogToCommandConsole($"{prefix} 💡 Streaming output. Press Stop to terminate.", isLocal);
            
            // IMPORTANT: Wait for the process to exit (but don't block the UI)
            // This keeps the method alive and the event handlers active
            localProcess.WaitForExit();
            
            // Process exited
            LogToCommandConsole($"{prefix} ⚠ Process exited with code: {localProcess.ExitCode}", isLocal);
        }
        catch (Exception ex)
        {
            LogToCommandConsole($"{prefix} ✗ Exception: {ex.Message}", isLocal);
        }
        finally
        {
            // Clean up: if this was our process, clear the reference
            if (benchProcess == localProcess)
            {
                benchProcess = null;
            }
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