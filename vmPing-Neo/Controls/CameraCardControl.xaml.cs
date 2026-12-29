using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using vmPing.Models;

namespace vmPing.Controls
{
    public partial class CameraCardControl : UserControl
    {
        public static readonly DependencyProperty IsDownPulseEnabledProperty =
            DependencyProperty.Register(
                nameof(IsDownPulseEnabled),
                typeof(bool),
                typeof(CameraCardControl),
                new PropertyMetadata(true));

        public bool IsDownPulseEnabled
        {
            get => (bool)GetValue(IsDownPulseEnabledProperty);
            set => SetValue(IsDownPulseEnabledProperty, value);
        }

        public event EventHandler<CameraFeed> CameraClicked;
        public event EventHandler<CameraFeed> RefreshRequested;

        public CameraCardControl()
        {
            InitializeComponent();
        }

        private void Card_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
        {
            if (DataContext is CameraFeed feed)
            {
                CameraClicked?.Invoke(this, feed);
            }
        }

        private void RefreshButton_Click(object sender, RoutedEventArgs e)
        {
            e.Handled = true;
            if (DataContext is CameraFeed feed)
            {
                RefreshRequested?.Invoke(this, feed);
            }
        }
    }
}
