using System;
using System.Collections.ObjectModel;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using vmPing.Configuration;
using vmPing.Interop;
using vmPing.Services;

namespace vmPing.Views
{
    public partial class ManageCamerasWindow : Window
    {
        private readonly ObservableCollection<CameraConfig> _cameras = new ObservableCollection<CameraConfig>();
        private bool _isInitializing = true;

        public bool CamerasChanged { get; private set; }

        public ManageCamerasWindow()
        {
            InitializeComponent();
            ThemeManager.RegisterWindow(this);

            _isInitializing = true;
            try
            {
                foreach (CameraConfig cam in ApplicationOptions.Cameras)
                {
                    _cameras.Add(cam.Clone());
                }

                CameraListBox.ItemsSource = _cameras;
                IncludeInRotationCheckBox.IsChecked = ApplicationOptions.IsCameraPagesInRotationEnabled;
                CameraRotationSecondsBox.Text = Math.Clamp(ApplicationOptions.CameraPageRotationIntervalSeconds, 0, 3600).ToString();
                SelectCurrentGridPreset();
            }
            finally
            {
                _isInitializing = false;
            }

            RefreshUiState();
        }

        private void SelectCurrentGridPreset()
        {
            string targetTag = $"{Math.Clamp(ApplicationOptions.CameraGridColumns, 1, 4)}x{Math.Clamp(ApplicationOptions.CameraGridRows, 1, 4)}";
            foreach (ComboBoxItem item in GridPresetCombo.Items)
            {
                if (string.Equals(item.Tag as string, targetTag, StringComparison.OrdinalIgnoreCase))
                {
                    GridPresetCombo.SelectedItem = item;
                    return;
                }
            }

            GridPresetCombo.SelectedIndex = 2; // 2x2 default
        }

        private void RefreshUiState()
        {
            int total = _cameras.Count;
            int enabled = _cameras.Count(c => c.IsEnabled);

            CameraCountSummaryText.Text = total == 0
                ? string.Empty
                : (enabled == total
                    ? $"{total} {(total == 1 ? "camera" : "cameras")}"
                    : $"{enabled}/{total} active");

            EmptyStatePanel.Visibility = total == 0 ? Visibility.Visible : Visibility.Collapsed;

            int idx = CameraListBox.SelectedIndex;
            bool hasSelection = idx >= 0 && idx < _cameras.Count;
            EditButton.IsEnabled = hasSelection;
            ToggleEnableButton.IsEnabled = hasSelection;
            ToggleEnableButton.Content = hasSelection && !_cameras[idx].IsEnabled ? "Resume" : "Pause";
            RemoveButton.IsEnabled = hasSelection;
            MoveUpButton.IsEnabled = hasSelection && idx > 0;
            MoveDownButton.IsEnabled = hasSelection && idx < _cameras.Count - 1;
        }

        private void PersistChanges()
        {
            ApplicationOptions.Cameras = _cameras.Select(c => c.Clone()).ToList();
            ApplicationOptions.IsCameraPagesInRotationEnabled = IncludeInRotationCheckBox.IsChecked == true;

            if (GridPresetCombo.SelectedItem is ComboBoxItem item && item.Tag is string tag)
            {
                string[] parts = tag.Split('x');
                if (parts.Length == 2
                    && int.TryParse(parts[0], out int cols)
                    && int.TryParse(parts[1], out int rows))
                {
                    ApplicationOptions.CameraGridColumns = Math.Clamp(cols, 1, 4);
                    ApplicationOptions.CameraGridRows = Math.Clamp(rows, 1, 4);
                }
            }

            if (int.TryParse(CameraRotationSecondsBox.Text, out int secs))
            {
                ApplicationOptions.CameraPageRotationIntervalSeconds = Math.Clamp(secs, 0, 3600);
            }

            ConfigFile.SaveCameras();
            CamerasChanged = true;
            RefreshUiState();
        }

        private void AddCamera_Click(object sender, RoutedEventArgs e)
        {
            CameraEditWindow editWnd = new CameraEditWindow
            {
                Owner = this
            };
            if (editWnd.ShowDialog() == true && editWnd.ResultCamera != null)
            {
                _cameras.Add(editWnd.ResultCamera);
                CameraListBox.SelectedItem = editWnd.ResultCamera;
                PersistChanges();
            }
        }

        private void EditCamera_Click(object sender, RoutedEventArgs e)
        {
            EditSelectedCamera();
        }

        private void CameraListBox_MouseDoubleClick(object sender, MouseButtonEventArgs e)
        {
            EditSelectedCamera();
        }

        private void EditSelectedCamera()
        {
            int idx = CameraListBox.SelectedIndex;
            if (idx < 0 || idx >= _cameras.Count)
            {
                return;
            }

            CameraEditWindow editWnd = new CameraEditWindow(_cameras[idx])
            {
                Owner = this
            };
            if (editWnd.ShowDialog() == true && editWnd.ResultCamera != null)
            {
                _cameras[idx] = editWnd.ResultCamera;
                CameraListBox.SelectedIndex = idx;
                PersistChanges();
            }
        }

        private void ToggleEnable_Click(object sender, RoutedEventArgs e)
        {
            int idx = CameraListBox.SelectedIndex;
            if (idx < 0 || idx >= _cameras.Count)
            {
                return;
            }

            CameraConfig updated = _cameras[idx].Clone();
            updated.IsEnabled = !updated.IsEnabled;
            _cameras[idx] = updated;
            CameraListBox.SelectedIndex = idx;
            PersistChanges();
        }

        private void RemoveCamera_Click(object sender, RoutedEventArgs e)
        {
            int idx = CameraListBox.SelectedIndex;
            if (idx < 0 || idx >= _cameras.Count)
            {
                return;
            }

            string name = _cameras[idx].Name;
            DialogWindow confirm = DialogWindow.WarningWindow(
                $"Remove \"{name}\"?",
                "Remove");
            confirm.Owner = this;
            if (confirm.ShowDialog() != true)
            {
                return;
            }

            _cameras.RemoveAt(idx);
            if (_cameras.Count > 0)
            {
                CameraListBox.SelectedIndex = Math.Min(idx, _cameras.Count - 1);
            }
            PersistChanges();
        }

        private void MoveUp_Click(object sender, RoutedEventArgs e)
        {
            int idx = CameraListBox.SelectedIndex;
            if (idx <= 0 || idx >= _cameras.Count)
            {
                return;
            }

            _cameras.Move(idx, idx - 1);
            CameraListBox.SelectedIndex = idx - 1;
            PersistChanges();
        }

        private void MoveDown_Click(object sender, RoutedEventArgs e)
        {
            int idx = CameraListBox.SelectedIndex;
            if (idx < 0 || idx >= _cameras.Count - 1)
            {
                return;
            }

            _cameras.Move(idx, idx + 1);
            CameraListBox.SelectedIndex = idx + 1;
            PersistChanges();
        }

        private void CameraListBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            RefreshUiState();
        }

        private void LayoutOption_Changed(object sender, RoutedEventArgs e)
        {
            if (!_isInitializing)
            {
                PersistChanges();
            }
        }

        private void GridPresetCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (!_isInitializing)
            {
                PersistChanges();
            }
        }

        private void CameraRotationSecondsBox_LostFocus(object sender, RoutedEventArgs e)
        {
            if (_isInitializing)
            {
                return;
            }

            if (!int.TryParse(CameraRotationSecondsBox.Text, out int val) || val < 0 || val > 3600)
            {
                CameraRotationSecondsBox.Text = ApplicationOptions.CameraPageRotationIntervalSeconds.ToString();
                return;
            }

            PersistChanges();
        }

        private void Close_Click(object sender, RoutedEventArgs e)
        {
            Close();
        }

        private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Escape)
            {
                Close();
                e.Handled = true;
            }
        }

        private void Window_SourceInitialized(object sender, EventArgs e)
        {
            NativeMethods.HideMinimizeAndMaximizeButtons(this);
        }
    }
}
