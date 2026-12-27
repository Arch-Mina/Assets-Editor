using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace Assets_Editor.Collection
{
    public partial class AddToCollectionDialog : Window
    {
        private readonly Dictionary<string, CheckBox> _chips =
            new(StringComparer.OrdinalIgnoreCase);

        /// <summary>
        /// Normalized (trimmed, lowercase, deduplicated) tags the user left
        /// toggled on. Populated when the dialog closes with <c>DialogResult=true</c>.
        /// </summary>
        public List<string> SelectedTags { get; private set; } = new();

        /// <param name="objectCount">Number of selected objects this batch will be tagged with. Shown in the header.</param>
        /// <param name="existingTags">Live vocabulary from the collection store (union of entry tags).</param>
        public AddToCollectionDialog(int objectCount, IEnumerable<string> existingTags)
        {
            InitializeComponent();

            HeaderText.Text = objectCount == 1
                ? "Tag the object you're adding to the collection."
                : $"Tag the {objectCount} objects you're adding to the collection.";

            if (existingTags != null)
            {
                foreach (var tag in existingTags
                             .Where(t => !string.IsNullOrWhiteSpace(t))
                             .Select(t => t.Trim().ToLowerInvariant())
                             .Distinct(StringComparer.OrdinalIgnoreCase)
                             .OrderBy(t => t, StringComparer.OrdinalIgnoreCase))
                {
                    AddChip(tag, isChecked: false);
                }
            }
        }

        private CheckBox AddChip(string tag, bool isChecked)
        {
            if (_chips.TryGetValue(tag, out var existing))
            {
                if (isChecked) existing.IsChecked = true;
                return existing;
            }

            var chip = new CheckBox
            {
                Content = tag,
                IsChecked = isChecked,
                Margin = new Thickness(0, 0, 6, 6),
                Padding = new Thickness(10, 2, 10, 2),
                MinWidth = 100,
                MinHeight = 28,
            };
            if (TryFindResource("MaterialDesignFilterChipPrimaryCheckBox") is Style chipStyle)
                chip.Style = chipStyle;

            TagChipsPanel.Children.Add(chip);
            _chips[tag] = chip;
            return chip;
        }

        private void AddTagButton_Click(object sender, RoutedEventArgs e) => CommitFreeformInput();

        private void NewTagInput_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter)
            {
                e.Handled = true;
                CommitFreeformInput();
            }
        }

        private void CommitFreeformInput()
        {
            string raw = NewTagInput.Text;
            NewTagInput.Clear();
            if (string.IsNullOrWhiteSpace(raw)) return;

            // Allow comma/space-separated input so users can dump several tags
            // in one go without cycling through Enter presses.
            foreach (var piece in raw.Split(new[] { ',', ';', ' ', '\t' },
                         StringSplitOptions.RemoveEmptyEntries))
            {
                string tag = piece.Trim().ToLowerInvariant();
                if (string.IsNullOrEmpty(tag)) continue;
                AddChip(tag, isChecked: true);
            }

            NewTagInput.Focus();
        }

        private void OkButton_Click(object sender, RoutedEventArgs e)
        {
            SelectedTags = _chips
                .Where(kv => kv.Value.IsChecked == true)
                .Select(kv => kv.Key)
                .ToList();

            DialogResult = true;
            Close();
        }

        private void CancelButton_Click(object sender, RoutedEventArgs e)
        {
            DialogResult = false;
            Close();
        }
    }
}
