using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using vmPing.Models;

namespace vmPing.Controls
{
    public partial class CameraCardControl : UserControl
    {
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
