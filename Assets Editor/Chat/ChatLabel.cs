using System.Linq;
using System.Text.RegularExpressions;
using System.Windows.Controls;
using System.Windows.Documents;

namespace Assets_Editor;

public sealed class ChatLabel : TextBlock
{
    private string caption = "";

    // Docking can repeatedly unload and reload a label. Build its inlines only
    // from the original string, never by rewriting the live WPF text tree.
    public string Caption
    {
        get => caption;
        set
        {
            value ??= "";
            if (caption == value) return;
            caption = value;
            Inlines.Clear();
            int start = 0;
            if (value.Any(Emoji.Wpf.EmojiData.MatchStart.Contains))
            {
                foreach (Match match in Emoji.Wpf.EmojiData.MatchOne.Matches(value))
                {
                    if (match.Index > start) Inlines.Add(new Run(value[start..match.Index]));
                    Inlines.Add(new Emoji.Wpf.EmojiInline { Text = match.Value });
                    start = match.Index + match.Length;
                }
            }
            if (start < value.Length) Inlines.Add(new Run(value[start..]));
        }
    }
}
