using System.Windows;
using System.Windows.Input;
using vmPing.Services;

namespace vmPing.Views
{
    public partial class RenameGroupWindow : Window
    {
        private readonly string _emptyErrorMessage;

        public string NewName { get; private set; }

        public RenameGroupWindow(
            string groupName,
            string windowTitle = null,
            string headerText = null,
            string emptyErrorMessage = null)
        {
            InitializeComponent();
            ThemeManager.RegisterWindow(this);

            if (!string.IsNullOrWhiteSpace(windowTitle))
            {
                Title = windowTitle;
            }
            if (!string.IsNullOrWhiteSpace(headerText))
            {
                HeaderText.Text = headerText;
            }
            _emptyErrorMessage = !string.IsNullOrWhiteSpace(emptyErrorMessage)
                ? emptyErrorMessage
                : "Please enter a name for the group.";

            GroupName.Text = groupName ?? string.Empty;
            GroupName.SelectAll();

            // Set initial keyboard focus.
            Loaded += (sender, e) => MoveFocus(new TraversalRequest(FocusNavigationDirection.Next));
        }

        private void Save_Click(object sender, RoutedEventArgs e)
        {
            string newName = GroupName.Text.Trim();
            if (newName.Length == 0)
            {
                DialogWindow errorWindow = DialogWindow.ErrorWindow(_emptyErrorMessage);
                errorWindow.Owner = this;
                errorWindow.ShowDialog();
                GroupName.Focus();
                return;
            }

            NewName = newName;
            DialogResult = true;
        }
    }
}
