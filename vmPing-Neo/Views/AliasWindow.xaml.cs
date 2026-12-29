using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Input;
using vmPing.Configuration;
using vmPing.Properties;
using vmPing.Services;

namespace vmPing.Views
{
    // Creates a new alias, or edits or removes an existing one.
    public partial class AliasWindow : Window
    {
        // The host and alias being edited. Null when creating a brand-new alias with no source host.
        private readonly string _originalHost;
        private readonly string _originalAlias;
        private readonly bool _hasSavedAlias;

        public string OriginalHost => _originalHost;
        public string OriginalAlias => _originalAlias;
        public string SavedHost { get; private set; }
        public string SavedAlias { get; private set; }
        public bool WasRemoved { get; private set; }

        public AliasWindow(string hostname = "", string currentDisplayAlias = null)
        {
            InitializeComponent();
            ThemeManager.RegisterWindow(this);

            hostname = (hostname ?? string.Empty).Trim();
            string trimmedDisplayAlias = (currentDisplayAlias ?? string.Empty).Trim();
            Hostname.Text = hostname;

            string savedAlias = null;
            if (!string.IsNullOrEmpty(hostname))
            {
                Alias.GetAll().TryGetValue(hostname, out savedAlias);
            }

            _hasSavedAlias = !string.IsNullOrEmpty(savedAlias);
            string effectiveAlias = !string.IsNullOrEmpty(trimmedDisplayAlias)
                ? trimmedDisplayAlias
                : savedAlias;

            if (!string.IsNullOrEmpty(hostname) && !string.IsNullOrEmpty(effectiveAlias))
            {
                _originalHost = hostname;
                _originalAlias = effectiveAlias;
                NewAlias.Text = effectiveAlias;
                Title = "Edit alias";
                Header.Text = "Edit an alias";
                RemoveButton.Visibility = Visibility.Visible;
            }
            else if (!string.IsNullOrEmpty(hostname))
            {
                // Pre-filled from a host tile without an alias yet: track the original host so editing
                // the host updates the tile and favorites rather than leaving an orphan alias behind.
                _originalHost = hostname;
                _originalAlias = string.Empty;
            }

            // Start in the alias box, with any existing alias selected.
            Loaded += (sender, e) =>
            {
                NewAlias.Focus();
                NewAlias.SelectAll();
            };
        }

        private void Save_Click(object sender, RoutedEventArgs e)
        {
            string hostname = Hostname.Text.Trim();
            string alias = NewAlias.Text.Trim();

            if (Alias.IsNameInvalid(alias))
            {
                ShowError(Strings.NewAlias_Error_InvalidAlias);
                NewAlias.Focus();
                NewAlias.SelectAll();
                return;
            }
            if (Alias.IsHostInvalid(hostname))
            {
                ShowError(Strings.NewAlias_Error_InvalidHost);
                Hostname.Focus();
                Hostname.SelectAll();
                return;
            }

            // Warn before replacing a different alias on another host.
            bool isHostChanged = !string.Equals(hostname, _originalHost, StringComparison.OrdinalIgnoreCase);
            Dictionary<string, string> aliases = Alias.GetAll();
            if (isHostChanged
                && aliases.TryGetValue(hostname, out string existingAlias)
                && !string.Equals(existingAlias, alias, StringComparison.OrdinalIgnoreCase))
            {
                DialogWindow warningWindow = DialogWindow.WarningWindow(
                    message: $"{hostname} already has the alias {existingAlias}. Would you like to replace it?",
                    confirmButtonText: Strings.DialogButton_Overwrite);
                warningWindow.Owner = this;
                if (warningWindow.ShowDialog() != true)
                {
                    return;
                }
            }

            // Changing the host moves the saved alias to the new host, preserving another device's alias if the IP was shared.
            if (_originalHost != null && isHostChanged && _hasSavedAlias)
            {
                if (!aliases.TryGetValue(_originalHost, out string oldSavedAlias)
                    || string.IsNullOrEmpty(_originalAlias)
                    || string.Equals(oldSavedAlias, _originalAlias, StringComparison.OrdinalIgnoreCase))
                {
                    Alias.Delete(_originalHost);
                }
            }

            Alias.Add(hostname, alias);
            SavedHost = hostname;
            SavedAlias = alias;
            WasRemoved = false;
            DialogResult = true;
        }

        private void Remove_Click(object sender, RoutedEventArgs e)
        {
            DialogWindow dialogWindow = new DialogWindow(
                icon: DialogWindow.DialogIcon.Warning,
                title: Strings.DialogTitle_ConfirmDelete,
                body: $"{Strings.ManageAliases_Warn_DeleteA} {NewAlias.Text.Trim()} {Strings.ManageAliases_Warn_DeleteB}",
                confirmationText: Strings.DialogButton_Remove,
                isCancelButtonVisible: true)
            {
                Owner = this
            };

            if (dialogWindow.ShowDialog() == true)
            {
                if (_hasSavedAlias
                    && Alias.GetAll().TryGetValue(_originalHost, out string currentSaved)
                    && (string.IsNullOrEmpty(_originalAlias)
                        || string.Equals(currentSaved, _originalAlias, StringComparison.OrdinalIgnoreCase)))
                {
                    Alias.Delete(_originalHost);
                }

                SavedHost = _originalHost;
                SavedAlias = null;
                WasRemoved = true;
                DialogResult = true;
            }
        }

        private void ShowError(string message)
        {
            DialogWindow errorWindow = DialogWindow.ErrorWindow(message);
            errorWindow.Owner = this;
            errorWindow.ShowDialog();
        }
    }
}
