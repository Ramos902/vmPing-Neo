using System;
using System.Windows;
using System.Windows.Input;
using vmPing.Models;
using vmPing.Services;

namespace vmPing.Views
{
    public partial class CameraZoomWindow : Window
    {
        private readonly CameraFeed _feed;
        private readonly Action<string> _refreshAction;

        public CameraZoomWindow(CameraFeed feed, Action<string> refreshAction)
        {
            InitializeComponent();
            ThemeManager.RegisterWindow(this);

            _feed = feed;
            _refreshAction = refreshAction;
            DataContext = feed;
            Title = string.IsNullOrWhiteSpace(feed?.Name) ? "Camera" : feed.Name;
        }

        private void Refresh_Click(object sender, RoutedEventArgs e)
        {
            if (_feed != null)
            {
                _refreshAction?.Invoke(_feed.Id);
            }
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
    }
}
