using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace tcpTrigger.GUI.Views
{
    // Keeps some space around a control that's scrolled into view when it gets focus, so it doesn't end up right at the
    // edge of the scrolling area. Going down, the space is below it, and going up, above it. Every window except the
    // monitor window.
    internal static class ScrollMargin
    {
        // The space kept above and below the control.
        private const double Space = 72;

        // Called once at startup. The handler runs for every element, before the ScrollViewer around it scrolls.
        public static void Register()
        {
            EventManager.RegisterClassHandler(typeof(FrameworkElement), FrameworkElement.RequestBringIntoViewEvent,
                new RequestBringIntoViewEventHandler(OnRequestBringIntoView));
        }

        private static void OnRequestBringIntoView(object sender, RequestBringIntoViewEventArgs e)
        {
            // Only a request for a whole control, handled at the control itself. The larger request made below has an
            // area set, so it passes through to the ScrollViewer.
            if (!e.TargetRect.IsEmpty || !(e.TargetObject is FrameworkElement element) || sender != element)
            {
                return;
            }

            // A control in a dropdown's popup isn't in any window.
            Window window = Window.GetWindow(element);
            if (window == null || window is MainWindow)
            {
                return;
            }

            // In a short scrolling area, the control plus the space may not fit. The ScrollViewer would then show the
            // top of the area, cutting off the control, so the space shrinks to what fits.
            ScrollViewer scrollViewer = FindScrollViewer(element);
            if (scrollViewer == null)
            {
                return;
            }
            double space = Math.Max(0, Math.Min(Space, (scrollViewer.ViewportHeight - element.ActualHeight) / 2));

            e.Handled = true;
            element.BringIntoView(new Rect(0, -space, element.ActualWidth, element.ActualHeight + space * 2));
        }

        // The ScrollViewer that scrolls the control into view: the nearest one around it.
        private static ScrollViewer FindScrollViewer(DependencyObject element)
        {
            DependencyObject parent = VisualTreeHelper.GetParent(element);
            while (parent != null && !(parent is ScrollViewer))
            {
                parent = VisualTreeHelper.GetParent(parent);
            }
            return (ScrollViewer)parent;
        }
    }
}
