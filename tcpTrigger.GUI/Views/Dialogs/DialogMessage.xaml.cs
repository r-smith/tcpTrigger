using System;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

namespace tcpTrigger.GUI.Views.Dialogs
{
    // A message with a title and an OK button, shown in a window's dialog overlay.
    public partial class DialogMessage : UserControl
    {
        public event EventHandler ConfirmClick;

        private readonly string _copyText;

        // Counts Copy clicks, so only the latest click puts the button back.
        private int _copyClicks;

        // If copyText is given, add a Copy button that puts it on the clipboard.
        public DialogMessage(string title, string message, string copyText = null)
        {
            InitializeComponent();
            Heading.Text = title;
            Message.Text = message;

            _copyText = copyText;
            if (copyText != null)
            {
                CopyButton.Visibility = Visibility.Visible;
            }

            // Move keyboard focus into the dialog, away from the inputs behind it.
            Loaded += (sender, e) => OkButton.Focus();
        }

        private void OK_Click(object sender, RoutedEventArgs e)
        {
            ConfirmClick?.Invoke(this, EventArgs.Empty);
        }

        private async void Copy_Click(object sender, RoutedEventArgs e)
        {
            int click = ++_copyClicks;
            try
            {
                Clipboard.SetText(_copyText);
                CopyText.Text = "Copied";
                CopiedCheck.Visibility = Visibility.Visible;
            }
            catch (ExternalException)
            {
                CopyText.Text = "Try again";
                CopiedCheck.Visibility = Visibility.Collapsed;
            }

            // Put the button back after a moment, unless it was clicked again since.
            await Task.Delay(2000);
            if (click == _copyClicks)
            {
                CopyText.Text = "_Copy";
                CopiedCheck.Visibility = Visibility.Collapsed;
            }
        }
    }
}
