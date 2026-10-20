using System.ComponentModel;
using Avalonia;
using Avalonia.Media;

namespace ZETL;

// Selection belongs to the data, including slips outside the realized viewport.
// A group or bulk operation publishes one change after updating all row values.
internal sealed class ZetlComposeSelection
{
    private readonly Group[] groups;

    public ZetlComposeSelection(IEnumerable<SlipDisplayItem> items, Func<ZetlBucket, bool> initiallyChecked)
    {
        groups = items.GroupBy(item => item.Bucket)
            .Select(items => new Group(this, items, initiallyChecked(items.Key))).ToArray();
        Rows = groups.SelectMany(group => new[] { group.Header }.Concat(group.Notes)).ToArray();
    }

    public IReadOnlyList<Row> Rows { get; }
    public IReadOnlyList<SlipDisplayItem> SelectedNotes => groups.SelectMany(group => group.Notes)
        .Where(row => row.IsChecked == true).Select(row => row.Item!).ToArray();
    public event Action? Changed;

    public void SetAllChecked(bool value)
    {
        foreach (var group in groups) group.SetAll(value);
        Changed?.Invoke();
    }

    internal sealed class Group
    {
        private readonly ZetlComposeSelection owner;
        private int checkedCount;

        public Group(ZetlComposeSelection owner, IGrouping<ZetlBucket, SlipDisplayItem> items, bool selected)
        {
            this.owner = owner;
            Notes = items.Select(item => new Row(this, item, ZetlStateRules.PreviewText(item.Slip.Text), selected)).ToArray();
            Header = new Row(this, null, $"{items.Key.Name.Trim()} ({Notes.Length})", selected);
            checkedCount = selected ? Notes.Length : 0;
        }

        public Row Header { get; }
        public Row[] Notes { get; }

        public void SetChecked(Row row, bool? value)
        {
            if (!row.IsHeader) value = value == true;
            if (row.IsChecked == value) return;
            if (row.IsHeader)
            {
                // As in the original three-state checkbox, clicking into the
                // indeterminate state clears the bucket's slips.
                SetAll(value == true);
            }
            else
            {
                checkedCount += value == true ? 1 : -1;
                row.SetValue(value == true);
                Header.SetValue(checkedCount == 0 ? false : checkedCount == Notes.Length ? true : null);
            }
            owner.Changed?.Invoke();
        }

        public void SetAll(bool value)
        {
            checkedCount = value ? Notes.Length : 0;
            Header.SetValue(value);
            foreach (var row in Notes) row.SetValue(value);
        }
    }

    internal sealed class Row(Group group, SlipDisplayItem? item, string label, bool selected) : INotifyPropertyChanged
    {
        private bool? isChecked = selected;
        public SlipDisplayItem? Item { get; } = item;
        public string Label { get; } = label;
        public bool IsHeader => Item is null;
        public FontWeight Weight => IsHeader ? FontWeight.SemiBold : FontWeight.Normal;
        public Thickness Indent => IsHeader ? new(0, 6, 0, 0) : new(22, 2, 0, 2);
        public bool? IsChecked
        {
            get => isChecked;
            set => group.SetChecked(this, value);
        }
        public event PropertyChangedEventHandler? PropertyChanged;

        internal void SetValue(bool? value)
        {
            if (isChecked == value) return;
            isChecked = value;
            PropertyChanged?.Invoke(this, new(nameof(IsChecked)));
        }
    }
}
