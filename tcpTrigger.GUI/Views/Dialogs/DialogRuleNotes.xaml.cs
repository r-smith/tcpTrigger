using System;
using System.Windows;
using System.Windows.Controls;

namespace tcpTrigger.GUI.Views.Dialogs
{
    // Edits an ignore rule's notes, in the editor's dialog overlay. The editor keeps the notes when OK is selected,
    // and saves them with the rule.
    public partial class DialogRuleNotes : UserControl
    {
        public event EventHandler OkClick;
        public event EventHandler CancelClick;

        public DialogRuleNotes(string notes)
        {
            InitializeComponent();
            NotesText.Text = notes;

            // Move keyboard focus into the dialog, away from the inputs behind it. The cursor starts at the beginning,
            // so long notes open on their first line.
            Loaded += (sender, e) =>
            {
                NotesText.Focus();
                NotesText.CaretIndex = 0;
                NotesText.ScrollToHome();
            };
        }

        public string Notes => NotesText.Text;

        private void Ok_Click(object sender, RoutedEventArgs e)
        {
            OkClick?.Invoke(this, EventArgs.Empty);
        }

        private void Cancel_Click(object sender, RoutedEventArgs e)
        {
            CancelClick?.Invoke(this, EventArgs.Empty);
        }
    }
}
