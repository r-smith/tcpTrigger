using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace tcpTrigger.GUI.Views.Controls
{
    // A password box with a button that shows or hides what's in it. It always starts hidden, and hides again when
    // focus leaves it, so a secret doesn't stay on screen after moving on to something else.
    public partial class SecretBox : UserControl
    {
        // Extra right padding in both boxes, so the text stays clear of the button.
        private const double ButtonSpace = 24;

        private string _placeholder;
        private bool _isPaddingSet;

        // Raised when the secret changes, whether it's typed while hidden or shown.
        public event RoutedEventHandler PasswordChanged;

        public SecretBox()
        {
            InitializeComponent();
        }

        // The secret. The password box always holds it, even while the text box is shown.
        public string Password
        {
            get { return HiddenBox.Password; }
            set
            {
                HiddenBox.Password = value ?? string.Empty;
                if (RevealButton.IsChecked == true)
                {
                    ShownBox.Text = HiddenBox.Password;
                }
            }
        }

        public int MaxLength
        {
            get { return HiddenBox.MaxLength; }
            set
            {
                HiddenBox.MaxLength = value;
                ShownBox.MaxLength = value;
            }
        }

        // Dim text shown while the box is empty, such as "(optional)".
        public string Placeholder
        {
            get { return _placeholder; }
            set
            {
                _placeholder = value;
                ShownBox.Tag = value;
                UpdatePlaceholder();
            }
        }

        // Both boxes take their padding from the window's styles, so they match its other boxes. Room for the button
        // is added on the right once those styles apply.
        private void SecretBox_Loaded(object sender, RoutedEventArgs e)
        {
            if (_isPaddingSet)
            {
                return;
            }
            _isPaddingSet = true;
            HiddenBox.Padding = AddButtonSpace(HiddenBox.Padding);
            ShownBox.Padding = AddButtonSpace(ShownBox.Padding);
        }

        private static Thickness AddButtonSpace(Thickness padding)
        {
            return new Thickness(padding.Left, padding.Top, padding.Right + ButtonSpace, padding.Bottom);
        }

        // Focus given to the control itself, such as after a failed check, goes to the box that's shown.
        protected override void OnGotKeyboardFocus(KeyboardFocusChangedEventArgs e)
        {
            base.OnGotKeyboardFocus(e);
            if (e.NewFocus == this)
            {
                GetShownInput().Focus();
            }
        }

        // Hides the secret when focus leaves the control, including when the window loses focus.
        protected override void OnIsKeyboardFocusWithinChanged(DependencyPropertyChangedEventArgs e)
        {
            base.OnIsKeyboardFocusWithinChanged(e);
            if (!(bool)e.NewValue)
            {
                RevealButton.IsChecked = false;
            }
        }

        private void RevealButton_Checked(object sender, RoutedEventArgs e)
        {
            ShownBox.Text = HiddenBox.Password;
            ShownBox.Visibility = Visibility.Visible;
            HiddenBox.Visibility = Visibility.Collapsed;
            RevealButton.ToolTip = "Hide";
        }

        private void RevealButton_Unchecked(object sender, RoutedEventArgs e)
        {
            HiddenBox.Visibility = Visibility.Visible;
            ShownBox.Visibility = Visibility.Collapsed;
            RevealButton.ToolTip = "Show";

            // Clear the text box, so the secret isn't left in it while it's hidden.
            ShownBox.Clear();
        }

        // Edits made while the secret is shown go straight into the password box.
        private void ShownBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (RevealButton.IsChecked == true)
            {
                HiddenBox.Password = ShownBox.Text;
            }
        }

        private void HiddenBox_PasswordChanged(object sender, RoutedEventArgs e)
        {
            UpdatePlaceholder();
            PasswordChanged?.Invoke(this, e);
        }

        // A password box can't check from XAML whether it's empty, so its placeholder is set here.
        private void UpdatePlaceholder()
        {
            HiddenBox.Tag = HiddenBox.Password.Length == 0 ? _placeholder : null;
        }

        // A password box's built-in scroller takes the mouse wheel even when there's nothing to scroll, which
        // stops the window from scrolling. Pass the wheel on to the parent instead.
        private void HiddenBox_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
        {
            e.Handled = true;
            MouseWheelEventArgs args = new MouseWheelEventArgs(e.MouseDevice, e.Timestamp, e.Delta)
            {
                RoutedEvent = MouseWheelEvent,
                Source = this
            };
            ((UIElement)Parent).RaiseEvent(args);
        }

        private Control GetShownInput()
        {
            return RevealButton.IsChecked == true ? (Control)ShownBox : HiddenBox;
        }
    }
}
