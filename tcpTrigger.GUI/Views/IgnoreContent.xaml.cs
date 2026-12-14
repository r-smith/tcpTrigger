using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Threading;
using tcpTrigger.GUI.Models;
using tcpTrigger.GUI.Services;
using tcpTrigger.GUI.Validation;
using tcpTrigger.GUI.Views.Dialogs;

namespace tcpTrigger.GUI.Views
{
    public partial class IgnoreContent : UserControl
    {
        private readonly IgnoreRule _selectedIgnoreRule;

        // The notes as edited in the notes dialog. They're saved to the rule with the rest of its inputs.
        private string _notes;

        // The expiry as set in the schedule dialog, or null if the rule never expires. Saved to the rule with the rest
        // of its inputs.
        private DateTime? _expires;

        // The active days and hours as set in the schedule dialog, as written in the configuration. Both are null if
        // the rule is always active. Saved to the rule with the rest of its inputs.
        private string _scheduleDays;
        private string _scheduleHours;

        // For creating a new rule.
        public IgnoreContent()
        {
            InitializeComponent();

            _selectedIgnoreRule = new IgnoreRule { IsEnabled = true };
            DataContext = _selectedIgnoreRule;
            SetNotes(_selectedIgnoreRule.Notes);
            SetExpiry(_selectedIgnoreRule.Expires);
            SetSchedule(_selectedIgnoreRule.ScheduleDays, _selectedIgnoreRule.ScheduleHours);
            ShowFormatHelp();
            ShowLocalAddresses();
        }

        // For editing an existing rule, or for a new rule that starts filled in.
        public IgnoreContent(IgnoreRule rule)
        {
            InitializeComponent();

            if (rule.Sources.Count > 0 && rule.Sources[0] == "any")
            {
                MatchAnySource.IsSelected = true;
            }
            else
            {
                SourceList.Text = string.Join(Environment.NewLine, rule.Sources);
            }

            if (rule.Destinations.Count > 0 && rule.Destinations[0] != "any")
            {
                LimitDestinations.IsChecked = true;
                DestinationList.Text = string.Join(", ", rule.Destinations);
            }

            if (rule.Services.Count > 0 && rule.Services[0] == "any")
            {
                MatchAnyService.IsSelected = true;
            }
            else
            {
                ServiceList.Text = string.Join(Environment.NewLine, rule.Services);
            }

            _selectedIgnoreRule = rule;
            DataContext = _selectedIgnoreRule;
            SetNotes(rule.Notes);
            SetExpiry(rule.Expires);
            SetSchedule(rule.ScheduleDays, rule.ScheduleHours);
            ShowFormatHelp();
            ShowLocalAddresses();
        }

        // The info icons show the same format help as the error messages. Screen readers get it from the boxes.
        private void ShowFormatHelp()
        {
            Style toolTipStyle = (Style)FindResource("HelpToolTip");
            SourceFormatHelp.ToolTip = new ToolTip { Content = s_sourceHelp, Style = toolTipStyle };
            ServiceFormatHelp.ToolTip = new ToolTip { Content = s_serviceHelp, Style = toolTipStyle };
            AutomationProperties.SetHelpText(SourceList, s_sourceHelp);
            AutomationProperties.SetHelpText(ServiceList, s_serviceHelp);
        }

        // Fills the local IP address link's menu with this computer's addresses. The link is hidden if none are found.
        private void ShowLocalAddresses()
        {
            List<string> addresses = LocalAddresses.GetAll();
            ContextMenu menu = LocalAddressLink.ContextMenu;
            foreach (string address in addresses)
            {
                MenuItem item = new MenuItem { Header = address };
                item.Click += (sender, e) => AddDestination(address);
                menu.Items.Add(item);
            }

            if (addresses.Count == 0)
            {
                LocalAddressLink.Visibility = Visibility.Collapsed;
            }
        }

        // Keeps the expiry, and shows it in a badge under the name.
        private void SetExpiry(DateTime? expires)
        {
            _expires = expires;
            ExpiresBadge.Content = null;
            ExpiredBadge.Content = null;
            if (expires.HasValue)
            {
                // Unlike the rules list's badges, these include the time.
                string time = DialogRuleSchedule.FormatTime(expires.Value);
                if (expires.Value <= DateTime.Now)
                {
                    ExpiredBadge.Content = "Expired " + time;
                }
                else
                {
                    ExpiresBadge.Content = "Expires " + time;
                }
            }
            UpdateRuleDetails();
        }

        // Keeps the active days and hours, and shows them in a badge under the name.
        private void SetSchedule(string days, string hours)
        {
            _scheduleDays = days;
            _scheduleHours = hours;
            ScheduleBadge.Content = ScheduleInput.BadgeText(days, hours);
            ScheduleErrorBadge.Content = ScheduleInput.IsUnreadable(days, hours) ? "Schedule not valid" : null;
            UpdateRuleDetails();
        }

        private void ScheduleLink_Click(object sender, RoutedEventArgs e)
        {
            EditorWindow window = (EditorWindow)Window.GetWindow(this);
            DialogRuleSchedule dialog = new DialogRuleSchedule(_expires, _scheduleDays, _scheduleHours);
            dialog.CancelClick += (s, args) => window.CloseOverlay();
            dialog.OkClick += (s, args) =>
            {
                SetExpiry(dialog.Expires);
                SetSchedule(dialog.ScheduleDays, dialog.ScheduleHours);
                window.CloseOverlay();
            };
            window.ShowOverlay(dialog);
        }

        // Keeps the notes. When there are notes, shows the glyph in the name box, with the notes in its tooltip.
        private void SetNotes(string notes)
        {
            _notes = notes;
            NotesGlyph.ToolTip = null;
            NotesGlyph.Visibility = notes.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
            if (notes.Length > 0)
            {
                NotesGlyph.ToolTip = new ToolTip { Content = notes, Style = (Style)FindResource("NotesToolTip") };
            }
        }

        // Shows the row under the name only when the rule has a schedule or an expiry. The heading below moves up a
        // little while it shows, since the row already adds space.
        private void UpdateRuleDetails()
        {
            bool hasDetails = _expires.HasValue || _scheduleDays != null || _scheduleHours != null;
            RuleDetails.Visibility = hasDetails ? Visibility.Visible : Visibility.Collapsed;
            IgnoreTrafficHeading.Margin = new Thickness(0, hasDetails ? 20 : 32, 0, 0);
        }

        // The glyph and badges open their dialogs on mouse down. The window starts dragging on any mouse down that
        // isn't handled, which would swallow the mouse up.
        private void NotesGlyph_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            e.Handled = true;
            NotesLink_Click(sender, e);
        }

        private void ScheduleBadge_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            e.Handled = true;
            ScheduleLink_Click(sender, e);
        }

        private void NotesLink_Click(object sender, RoutedEventArgs e)
        {
            EditorWindow window = (EditorWindow)Window.GetWindow(this);
            DialogRuleNotes dialog = new DialogRuleNotes(_notes);
            dialog.CancelClick += (s, args) => window.CloseOverlay();
            dialog.OkClick += (s, args) =>
            {
                // The notes box shows vertical tabs and form feeds as line breaks, but the config can't store them.
                // Make them real line breaks, so the notes look the same after saving.
                string notes = dialog.Notes.Replace("\v", Environment.NewLine).Replace("\f", Environment.NewLine);
                SetNotes(notes.Trim());
                window.CloseOverlay();
            };
            window.ShowOverlay(dialog);
        }

        // Opens the menu of this computer's addresses below the link.
        private void LocalAddressLink_Click(object sender, RoutedEventArgs e)
        {
            ContextMenu menu = LocalAddressLink.ContextMenu;
            menu.PlacementTarget = LocalAddressLink;
            menu.Placement = PlacementMode.Bottom;
            menu.IsOpen = true;
        }

        // While the menu is open, the link ignores clicks, so clicking it again just closes the menu.
        private void LocalAddressMenu_Opened(object sender, RoutedEventArgs e)
        {
            LocalAddressLink.IsHitTestVisible = false;
        }

        private void LocalAddressMenu_Closed(object sender, RoutedEventArgs e)
        {
            LocalAddressLink.IsHitTestVisible = true;
        }

        // Adds an address to the end of the destination box after a comma, unless it's already listed.
        private void AddDestination(string address)
        {
            DestinationList.Focus();
            if (IgnoreRuleInput.ParseEntries(DestinationList.Text).Contains(address))
            {
                return;
            }

            // Replace any trailing spaces, so the address always follows a single ", ".
            string text = DestinationList.Text;
            string trimmed = text.TrimEnd();
            string separator = "";
            if (trimmed.Length > 0)
            {
                separator = trimmed.EndsWith(",") ? " " : ", ";
            }
            DestinationList.Select(trimmed.Length, text.Length - trimmed.Length);
            DestinationList.SelectedText = separator + address;
            DestinationList.CaretIndex = DestinationList.Text.Length;
        }

        // A one-line box keeps only the first line of pasted text, so join pasted lines with commas instead.
        private void DestinationList_Pasting(object sender, DataObjectPastingEventArgs e)
        {
            string text = e.SourceDataObject.GetData(DataFormats.UnicodeText, true) as string;
            if (text == null)
            {
                return;
            }

            string[] lines = text.Split(new[] { "\r\n", "\r", "\n" }, StringSplitOptions.RemoveEmptyEntries);
            if (lines.Length < 2)
            {
                return;
            }

            DataObject data = new DataObject();
            data.SetText(string.Join(", ", lines));
            e.DataObject = data;
        }

        // Start with the name textbox selected.
        private void UserControl_Loaded(object sender, RoutedEventArgs e)
        {
            FriendlyName.Focus();
            FriendlyName.CaretIndex = FriendlyName.Text.Length;
        }

        public IgnoreRule GetNewRule()
        {
            UpdateRuleData();
            _selectedIgnoreRule.Created = DateTime.Now;
            return _selectedIgnoreRule;
        }

        public void UpdateRuleData()
        {
            FriendlyName.GetBindingExpression(TextBox.TextProperty)?.UpdateSource();
            EnabledState.GetBindingExpression(CheckBox.IsCheckedProperty)?.UpdateSource();

            _selectedIgnoreRule.Modified = DateTime.Now;
            _selectedIgnoreRule.Notes = _notes;
            _selectedIgnoreRule.Expires = _expires;
            _selectedIgnoreRule.ScheduleDays = _scheduleDays;
            _selectedIgnoreRule.ScheduleHours = _scheduleHours;

            if (MatchAnySource.IsSelected)
            {
                _selectedIgnoreRule.Sources = new List<string> { "any" };
            }
            else
            {
                _selectedIgnoreRule.Sources = IgnoreRuleInput.SortAddresses(IgnoreRuleInput.ParseEntries(SourceList.Text));
            }

            if (LimitDestinations.IsChecked == true)
            {
                _selectedIgnoreRule.Destinations = IgnoreRuleInput.SortAddresses(IgnoreRuleInput.ParseEntries(DestinationList.Text));
            }
            else
            {
                _selectedIgnoreRule.Destinations = new List<string> { "any" };
            }

            if (MatchAnyService.IsSelected)
            {
                _selectedIgnoreRule.Services = new List<string> { "any" };
            }
            else
            {
                _selectedIgnoreRule.Services = IgnoreRuleInput.SortServices(IgnoreRuleInput.ParseEntries(ServiceList.Text));
            }
        }

        public ValidationOutcome ValidateInputs()
        {
            if (string.IsNullOrWhiteSpace(FriendlyName.Text))
            {
                return ValidationOutcome.Invalid("Please enter a rule name.", FriendlyName);
            }

            if (MatchSpecificSources.IsSelected)
            {
                if (string.IsNullOrWhiteSpace(SourceList.Text))
                {
                    return ValidationOutcome.Invalid("Please enter at least one source IP address." + s_paragraph + s_addressFormatHelp, SourceList);
                }

                string invalidSource = IgnoreRuleInput.GetFirstInvalidAddress(SourceList.Text);
                if (invalidSource != null)
                {
                    return ValidationOutcome.Invalid($"'{invalidSource}' is not a valid source IP address." + s_paragraph + s_addressFormatHelp, SourceList);
                }
            }

            if (LimitDestinations.IsChecked == true)
            {
                if (string.IsNullOrWhiteSpace(DestinationList.Text))
                {
                    return ValidationOutcome.Invalid("Please enter at least one destination IP address." + s_paragraph + s_addressFormatHelp, DestinationList);
                }

                string invalidDestination = IgnoreRuleInput.GetFirstInvalidAddress(DestinationList.Text);
                if (invalidDestination != null)
                {
                    return ValidationOutcome.Invalid($"'{invalidDestination}' is not a valid destination IP address." + s_paragraph + s_addressFormatHelp, DestinationList);
                }
            }

            if (MatchSpecificServices.IsSelected)
            {
                if (string.IsNullOrWhiteSpace(ServiceList.Text))
                {
                    return ValidationOutcome.Invalid("Please enter at least one port or protocol." + s_paragraph + s_serviceFormatHelp, ServiceList);
                }

                string invalidService = IgnoreRuleInput.GetFirstInvalidService(ServiceList.Text);
                if (invalidService != null)
                {
                    return ValidationOutcome.Invalid($"'{invalidService}' is not a valid port or protocol." + s_paragraph + s_serviceFormatHelp, ServiceList);
                }
            }

            return ValidationOutcome.ValidResult;
        }

        private static readonly string s_paragraph = Environment.NewLine + Environment.NewLine;

        private static readonly string s_addressFormatHelp =
            "Enter one per line, or separate them with commas, as:" + Environment.NewLine
            + "- A single IP address, such as 192.168.0.1 or fe80::1" + Environment.NewLine
            + "- An IPv4 range, such as 192.168.0.1-100" + Environment.NewLine
            + "- CIDR notation, such as 192.168.0.0/24 or fd00::/8";

        private static readonly string s_serviceFormatHelp =
            "Enter one per line, or separate them with commas, as:" + Environment.NewLine
            + "- A protocol: tcp, udp, or icmp (ping)" + Environment.NewLine
            + "- Name poisoning: namepoison" + Environment.NewLine
            + "- A TCP port, such as 443" + Environment.NewLine
            + "- A TCP port range, such as 8000-9000" + Environment.NewLine
            + "- A UDP port or port range, such as udp:53 or udp:5000-6000";

        // The help icons' tooltips: what each list is for, then its formats. These come after the formats, which
        // must already be set when these are built.
        private static readonly string s_sourceHelp =
            "The IP addresses of the computers whose traffic you want to ignore. Or choose" + Environment.NewLine
            + "\"any IP address\" to ignore traffic from all computers reaching the ports or protocols" + Environment.NewLine
            + "listed under Port." + Environment.NewLine
            + Environment.NewLine
            + s_addressFormatHelp;

        private static readonly string s_serviceHelp =
            "Which of this computer's ports or protocols to ignore traffic on. "
            + "Or choose \"any port\"" + Environment.NewLine
            + "to ignore all traffic from the computers listed under From." + Environment.NewLine
            + Environment.NewLine
            + "From and Port work together: traffic is ignored only if it matches both. "
            + "They can't both" + Environment.NewLine
            + "be set to \"any\"." + Environment.NewLine
            + Environment.NewLine
            + s_serviceFormatHelp;

        private void SourceMatch_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            // Skip while the editor loads, so the name box keeps the focus and Tab wraps back to it.
            if (!IsLoaded)
            {
                return;
            }

            if (MatchAnySource?.IsSelected == true && MatchAnyService?.IsSelected == true && MatchSpecificServices != null)
            {
                MatchSpecificServices.IsSelected = true;
                ServiceList?.Focus();
            }
            else if (MatchAnySource?.IsSelected == true)
            {
                ServiceList?.Focus();
            }
            else if (MatchSpecificSources?.IsSelected == true)
            {
                SourceList?.Focus();
            }
        }

        // Puts the cursor in the destination box when the link opens it. The box isn't laid out
        // yet when this runs, so wait for that. Skip it while the page loads, so the name box
        // keeps the focus when editing a rule that has destinations.
        private void LimitDestinations_Checked(object sender, RoutedEventArgs e)
        {
            if (!IsLoaded)
            {
                return;
            }

            Dispatcher.BeginInvoke(new Action(() => DestinationList.Focus()), DispatcherPriority.Loaded);
        }

        private void ServiceMatch_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            // Skip while the editor loads, so the name box keeps the focus and Tab wraps back to it.
            if (!IsLoaded)
            {
                return;
            }

            if (MatchAnyService?.IsSelected == true && MatchAnySource?.IsSelected == true && MatchSpecificSources != null)
            {
                MatchSpecificSources.IsSelected = true;
                SourceList?.Focus();
            }
            else if (MatchAnyService?.IsSelected == true)
            {
                SourceList?.Focus();
            }
            else if (MatchSpecificServices?.IsSelected == true)
            {
                ServiceList?.Focus();
            }
        }
    }
}
