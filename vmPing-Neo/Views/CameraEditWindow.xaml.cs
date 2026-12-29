using System;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using vmPing.Configuration;
using vmPing.Interop;
using vmPing.Services;

namespace vmPing.Views
{
    public partial class CameraEditWindow : Window
    {
        private readonly string _cameraId;
        private bool _isInitializing = true;
        private bool _isPasswordVisible;
        private int _savedHttpPort = 80;
        private int _savedRtspPort = 554;
        private CancellationTokenSource _testCts;

        public CameraConfig ResultCamera { get; private set; }

        public CameraEditWindow(CameraConfig existing = null)
        {
            InitializeComponent();
            ThemeManager.RegisterWindow(this);

            _isInitializing = true;
            try
            {
                CameraConfig source = existing?.Clone() ?? new CameraConfig();
                source.Normalize();

                _cameraId = source.Id;
                _savedHttpPort = source.HttpPort;
                _savedRtspPort = source.RtspPort;

                bool isEdit = existing != null;
                Title = isEdit ? "Edit Camera" : "Add Camera";
                HeaderTitleText.Text = isEdit ? "Edit Camera" : "Add Camera";

                CameraNameBox.Text = source.Name;
                IsEnabledCheckBox.IsChecked = source.IsEnabled;
                AlertOnDownCheckBox.IsChecked = source.AlertOnDown;

                SnapshotModeRadio.IsChecked = source.StreamMode == CameraStreamMode.SnapshotHttp;
                RtspModeRadio.IsChecked = source.StreamMode == CameraStreamMode.Rtsp;

                IntelbrasPresetRadio.IsChecked = source.Preset == CameraPreset.Intelbras;
                CustomPresetRadio.IsChecked = source.Preset == CameraPreset.CustomUrl;

                HostBox.Text = source.Host;
                ChannelBox.Text = source.Channel.ToString();
                PortBox.Text = source.StreamMode == CameraStreamMode.SnapshotHttp
                    ? _savedHttpPort.ToString()
                    : _savedRtspPort.ToString();

                CustomSnapshotUrlBox.Text = source.CustomSnapshotUrl;
                CustomRtspUrlBox.Text = source.CustomRtspUrl;
                CustomRtspHdUrlBox.Text = source.CustomRtspHdUrl;

                UsernameBox.Text = source.Username;
                PasswordInputBox.Password = source.Password;
                PasswordVisibleBox.Text = source.Password;

                IntervalBox.Text = source.SnapshotIntervalSeconds.ToString();
                FailureThresholdBox.Text = source.FailureThreshold.ToString();
            }
            finally
            {
                _isInitializing = false;
            }

            UpdateUiState();
            UpdateUrlPreview();
            CameraNameBox.Focus();
        }

        private bool IsSnapshotMode => SnapshotModeRadio.IsChecked == true;
        private bool IsIntelbrasPreset => IntelbrasPresetRadio.IsChecked == true;

        private void ModeOrPreset_Changed(object sender, RoutedEventArgs e)
        {
            if (_isInitializing || !IsLoaded)
            {
                return;
            }

            if (sender == SnapshotModeRadio && int.TryParse(PortBox.Text, out int prevRtsp) && prevRtsp > 0 && prevRtsp <= 65535)
            {
                _savedRtspPort = prevRtsp;
                PortBox.Text = _savedHttpPort.ToString();
            }
            else if (sender == RtspModeRadio && int.TryParse(PortBox.Text, out int prevHttp) && prevHttp > 0 && prevHttp <= 65535)
            {
                _savedHttpPort = prevHttp;
                PortBox.Text = _savedRtspPort.ToString();
            }

            UpdateUiState();
            UpdateUrlPreview();
        }

        private void UpdateUiState()
        {
            bool isSnapshot = IsSnapshotMode;
            bool isIntelbras = IsIntelbrasPreset;

            IntelbrasFieldsPanel.Visibility = isIntelbras ? Visibility.Visible : Visibility.Collapsed;
            CustomUrlFieldsPanel.Visibility = isIntelbras ? Visibility.Collapsed : Visibility.Visible;

            CustomSnapshotRow.Visibility = isSnapshot ? Visibility.Visible : Visibility.Collapsed;
            CustomRtspRows.Visibility = isSnapshot ? Visibility.Collapsed : Visibility.Visible;

            IntervalBox.IsEnabled = isSnapshot;
        }

        private void UrlInputs_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (_isInitializing || UrlPreviewText == null)
            {
                return;
            }

            if (sender == PortBox && int.TryParse(PortBox.Text, out int p) && p > 0 && p <= 65535)
            {
                if (IsSnapshotMode) _savedHttpPort = p;
                else _savedRtspPort = p;
            }

            UpdateUrlPreview();
        }

        private void UpdateUrlPreview()
        {
            CameraConfig previewConfig = BuildConfigFromInputs();
            string url = previewConfig.GetSafePreviewUrl();
            UrlPreviewText.Text = url;
            UrlPreviewText.Visibility = string.IsNullOrEmpty(url)
                ? Visibility.Collapsed
                : Visibility.Visible;
        }

        private string GetCurrentPassword()
        {
            return _isPasswordVisible ? PasswordVisibleBox.Text : PasswordInputBox.Password;
        }

        private void TogglePassword_Click(object sender, RoutedEventArgs e)
        {
            if (_isPasswordVisible)
            {
                PasswordInputBox.Password = PasswordVisibleBox.Text;
                PasswordVisibleBox.Visibility = Visibility.Collapsed;
                PasswordInputBox.Visibility = Visibility.Visible;
                TogglePasswordButton.Content = "Show";
                _isPasswordVisible = false;
            }
            else
            {
                PasswordVisibleBox.Text = PasswordInputBox.Password;
                PasswordInputBox.Visibility = Visibility.Collapsed;
                PasswordVisibleBox.Visibility = Visibility.Visible;
                TogglePasswordButton.Content = "Hide";
                _isPasswordVisible = true;
            }
        }

        private CameraConfig BuildConfigFromInputs()
        {
            int parsedPort = int.TryParse(PortBox.Text, out int p) ? p : (IsSnapshotMode ? 80 : 554);
            int httpPort = IsSnapshotMode ? parsedPort : _savedHttpPort;
            int rtspPort = IsSnapshotMode ? _savedRtspPort : parsedPort;

            CameraConfig config = new CameraConfig
            {
                Id = _cameraId,
                Name = CameraNameBox.Text,
                IsEnabled = IsEnabledCheckBox.IsChecked == true,
                AlertOnDown = AlertOnDownCheckBox.IsChecked == true,
                StreamMode = IsSnapshotMode ? CameraStreamMode.SnapshotHttp : CameraStreamMode.Rtsp,
                Preset = IsIntelbrasPreset ? CameraPreset.Intelbras : CameraPreset.CustomUrl,
                Host = HostBox.Text,
                HttpPort = httpPort,
                RtspPort = rtspPort,
                Channel = int.TryParse(ChannelBox.Text, out int ch) ? ch : 1,
                CustomSnapshotUrl = CustomSnapshotUrlBox.Text,
                CustomRtspUrl = CustomRtspUrlBox.Text,
                CustomRtspHdUrl = CustomRtspHdUrlBox.Text,
                Username = UsernameBox.Text,
                Password = GetCurrentPassword(),
                SnapshotIntervalSeconds = int.TryParse(IntervalBox.Text, out int interval) ? interval : 3,
                FailureThreshold = int.TryParse(FailureThresholdBox.Text, out int fails) ? fails : 3
            };
            config.Normalize();
            return config;
        }

        private async void TestConnection_Click(object sender, RoutedEventArgs e)
        {
            CameraConfig candidate = BuildConfigFromInputs();
            if (string.IsNullOrWhiteSpace(candidate.Name))
            {
                candidate.Name = "Test";
            }

            if (!candidate.Validate(out string validationError))
            {
                TestStatusText.Foreground = (Brush)FindResource("Theme.Status.Accent.Down");
                TestStatusText.Text = validationError;
                return;
            }

            _testCts?.Cancel();
            _testCts?.Dispose();
            _testCts = new CancellationTokenSource();

            TestConnectionButton.IsEnabled = false;
            TestConnectionButton.Content = "Testing...";
            TestStatusText.Foreground = (Brush)FindResource("Theme.Text.Secondary");
            TestStatusText.Text = "Connecting...";

            try
            {
                CameraConnectionTestResult result = await CameraMonitorService.TestConnectionAsync(candidate, _testCts.Token);
                if (!IsLoaded)
                {
                    return;
                }

                if (result.Success)
                {
                    TestStatusText.Foreground = (Brush)FindResource("Theme.Status.Accent.Up");
                    TestStatusText.Text = result.Message;
                    if (result.PreviewFrame != null)
                    {
                        PreviewImage.Source = result.PreviewFrame;
                        PreviewPlaceholder.Visibility = Visibility.Collapsed;
                    }
                    else
                    {
                        PreviewImage.Source = null;
                        PreviewPlaceholderText.Text = "RTSP OK";
                        PreviewPlaceholderText.Visibility = Visibility.Visible;
                        PreviewPlaceholder.Visibility = Visibility.Visible;
                    }
                }
                else
                {
                    TestStatusText.Foreground = (Brush)FindResource("Theme.Status.Accent.Down");
                    TestStatusText.Text = result.Message;
                }
            }
            catch (OperationCanceledException)
            {
                // Window closed or new test started.
            }
            finally
            {
                if (IsLoaded)
                {
                    TestConnectionButton.IsEnabled = true;
                    TestConnectionButton.Content = "Test";
                }
            }
        }

        private void Save_Click(object sender, RoutedEventArgs e)
        {
            CameraConfig config = BuildConfigFromInputs();
            if (!config.Validate(out string errorMessage))
            {
                DialogWindow err = DialogWindow.ErrorWindow(errorMessage);
                err.Owner = this;
                err.ShowDialog();
                return;
            }

            ResultCamera = config;
            DialogResult = true;
        }

        private void Numeric_PreviewTextInput(object sender, TextCompositionEventArgs e)
        {
            Regex regex = new Regex("[^0-9]+");
            e.Handled = regex.IsMatch(e.Text);
        }

        protected override void OnClosed(EventArgs e)
        {
            _testCts?.Cancel();
            _testCts?.Dispose();
            base.OnClosed(e);
        }

        private void Window_SourceInitialized(object sender, EventArgs e)
        {
            NativeMethods.HideMinimizeAndMaximizeButtons(this);
        }
    }
}
