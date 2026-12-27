using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows.Media;

namespace Assets_Editor.Editor.Import
{
    public sealed class DiffRowViewModel : INotifyPropertyChanged
    {
        public DiffRowViewModel(AppearanceDiff diff)
        {
            Diff = diff;
        }

        public AppearanceDiff Diff { get; }
        public uint Id => Diff.Id;
        public DiffKind Kind => Diff.Kind;
        public string TypeLabel => Diff.TypeLabel;
        public string KindLabel => Diff.KindLabel;
        public string Title => $"{TypeLabel} #{Id}";

        public string Subtitle => Kind switch
        {
            DiffKind.New => "Only in imported client",
            DiffKind.Removed => "Only in your project",
            DiffKind.Changed => string.IsNullOrWhiteSpace(Diff.Summary) ? "Changed" : Diff.Summary,
            _ => "Identical",
        };

        public string ActionHint => Kind switch
        {
            DiffKind.New => "Import adds this appearance.",
            DiffKind.Removed => "Not deleted automatically.",
            DiffKind.Changed => "Replace updates your project copy.",
            _ => "No action needed.",
        };

        private ImageSource _importThumb;
        private ImageSource _mainThumb;

        public ImageSource ImportThumb
        {
            get => _importThumb;
            set
            {
                if (_importThumb == value) return;
                _importThumb = value;
                OnPropertyChanged();
            }
        }

        public ImageSource MainThumb
        {
            get => _mainThumb;
            set
            {
                if (_mainThumb == value) return;
                _mainThumb = value;
                OnPropertyChanged();
            }
        }

        public event PropertyChangedEventHandler PropertyChanged;

        private void OnPropertyChanged([CallerMemberName] string name = null) =>
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }
}
