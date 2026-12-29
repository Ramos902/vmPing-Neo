using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using vmPing.Configuration;
using vmPing.Interop;
using vmPing.Properties;
using vmPing.Services;

namespace vmPing.Views
{
    public partial class ManageAliasesWindow : Window
    {
        public sealed class AliasChange
        {
            public string OriginalHost { get; set; }
            public string OriginalAlias { get; set; }
            public string NewHost { get; set; }
            public string NewAlias { get; set; }
            public bool WasRemoved { get; set; }
        }

        public List<AliasChange> AppliedChanges { get; } = new List<AliasChange>();

        public ManageAliasesWindow()
        {
            InitializeComponent();
            ThemeManager.RegisterWindow(this);
            RefreshAliasList();

            // Button access keys only work with Alt, like in Manage favorites.
            AccessKeyManager.AddAccessKeyPressedHandler(this, (sender, e) =>
            {
                if ((Keyboard.Modifiers & ModifierKeys.Alt) == 0)
                {
                    e.Target = null;
                    e.Handled = true;
                }
            });
        }

        public void RefreshAliasList()
        {
            List<KeyValuePair<string, string>> aliases = Alias.GetAll()
                .OrderBy(alias => alias.Value, StringComparer.CurrentCultureIgnoreCase)
                .ToList();

            Aliases.ItemsSource = aliases;
        }

        private void Remove_Click(object sender, RoutedEventArgs e)
        {
            KeyValuePair<string, string>? selected = GetSelectedAlias();
            if (selected == null)
            {
                return;
            }

            DialogWindow dialogWindow = new DialogWindow(
                icon: DialogWindow.DialogIcon.Warning,
                title: Strings.DialogTitle_ConfirmDelete,
                body: $"{Strings.ManageAliases_Warn_DeleteA} {selected.Value.Value} {Strings.ManageAliases_Warn_DeleteB}",
                confirmationText: Strings.DialogButton_Remove,
                isCancelButtonVisible: true)
            {
                Owner = this
            };

            if (dialogWindow.ShowDialog() == true)
            {
                Alias.Delete(selected.Value.Key);
                Favorite.UpdateHostReferences(
                    oldHost: selected.Value.Key,
                    oldAlias: selected.Value.Value,
                    newHost: selected.Value.Key,
                    newAlias: null,
                    removeInlineLabel: true);
                AppliedChanges.Add(new AliasChange
                {
                    OriginalHost = selected.Value.Key,
                    OriginalAlias = selected.Value.Value,
                    NewHost = selected.Value.Key,
                    NewAlias = null,
                    WasRemoved = true
                });
                RefreshAliasList();
            }
        }

        private void Edit_Click(object sender, RoutedEventArgs e)
        {
            KeyValuePair<string, string>? selected = GetSelectedAlias();
            if (selected == null)
            {
                return;
            }

            AliasWindow editWindow = new AliasWindow(selected.Value.Key, selected.Value.Value)
            {
                Owner = this
            };

            if (editWindow.ShowDialog() == true)
            {
                Favorite.UpdateHostReferences(
                    oldHost: editWindow.OriginalHost,
                    oldAlias: editWindow.OriginalAlias,
                    newHost: editWindow.SavedHost,
                    newAlias: editWindow.SavedAlias,
                    removeInlineLabel: editWindow.WasRemoved);
                AppliedChanges.Add(new AliasChange
                {
                    OriginalHost = editWindow.OriginalHost,
                    OriginalAlias = editWindow.OriginalAlias,
                    NewHost = editWindow.SavedHost,
                    NewAlias = editWindow.SavedAlias,
                    WasRemoved = editWindow.WasRemoved
                });
                RefreshAliasList();
            }
        }

        private void New_Click(object sender, RoutedEventArgs e)
        {
            AliasWindow newWindow = new AliasWindow
            {
                Owner = this
            };

            if (newWindow.ShowDialog() == true)
            {
                RefreshAliasList();
            }
        }

        private void Aliases_MouseDoubleClick(object sender, MouseButtonEventArgs e)
        {
            // Only edit when a row was double-clicked, not a column header or the scroll bar.
            if (ItemsControl.ContainerFromElement(Aliases, (DependencyObject)e.OriginalSource) is DataGridRow)
            {
                Edit_Click(sender, e);
            }
        }

        private void Aliases_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter)
            {
                Edit_Click(sender, e);
                e.Handled = true;
            }
            else if (e.Key == Key.Delete)
            {
                Remove_Click(sender, e);
                e.Handled = true;
            }
        }

        private KeyValuePair<string, string>? GetSelectedAlias()
        {
            KeyValuePair<string, string>? selected = Aliases.SelectedItem as KeyValuePair<string, string>?;
            return selected.HasValue ? selected : null;
        }

        private void Window_SourceInitialized(object sender, EventArgs e)
        {
            NativeMethods.HideMinimizeAndMaximizeButtons(this);
        }

        private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Escape)
            {
                Close();
            }
        }
    }
}
