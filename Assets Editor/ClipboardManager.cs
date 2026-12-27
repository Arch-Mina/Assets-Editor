using System;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;

namespace Assets_Editor;

/// <summary>
/// Manages the clipboard safely. Prevents crashes and resolves issues with clipboard accessibility.
/// </summary>
public class ClipboardManager {
    public static void CopyText(string text, string thingName, MessageStatus subscriber) {
        CopyText(text, thingName, subscriber.ShowMessage);
    }

    public static void CopyText(string text, string thingName, Action<string> notify) {
        TryCopyAsync(text, thingName, notify, 10);
    }

    private static async void TryCopyAsync(string text, string thingName, Action<string> notify, int remainingRetries) {
        bool success = false;
        string? exceptionMessage = null;
        int delayMs = 100;

        // STA thread is required for clipboard
        await Task.Run(() => {
            Thread staThread = new(() => {
                try {
                    Clipboard.SetText(text);
                    success = true;
                } catch (Exception e) {
                    exceptionMessage = e.Message;
                }
            });
            staThread.SetApartmentState(ApartmentState.STA);
            staThread.Start();
            staThread.Join();
        });

        if (success) {
            Application.Current.Dispatcher.Invoke(() => notify($"{thingName} copied to clipboard."));
        } else if (remainingRetries > 0) {
            // Reschedule itself after a short delay
            await Task.Delay(delayMs);
            TryCopyAsync(text, thingName, notify, remainingRetries - 1);
        } else {
            Application.Current.Dispatcher.Invoke(() => notify(exceptionMessage ?? "Clipboard unavailable."));
        }
    }
}
