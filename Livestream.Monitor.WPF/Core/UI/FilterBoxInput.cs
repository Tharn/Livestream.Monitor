using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace Livestream.Monitor.WPF.Core.UI
{
    /// <summary>
    /// Keyboard and mouse handling of an editable filter combo box: Enter or a click on a suggestion applies the text,
    /// Escape puts the filter in use back. Typing and leaving the box change nothing.
    /// </summary>
    public static class FilterBoxInput
    {
        /// <summary>For PreviewKeyDown, so it also sees the keys the combo box handles itself.</summary>
        public static void OnKeyDown(KeyEventArgs e, Action apply, Action cancel)
        {
            if (e == null) return;

            // The combo box first puts a suggestion chosen with the arrow keys into its text, so apply afterwards.
            if (e.Key == Key.Enter) AfterInput(e, apply);
            else if (e.Key == Key.Escape) cancel();
        }

        /// <summary>For PreviewMouseLeftButtonUp, which also arrives from the suggestions in the drop-down.</summary>
        public static void OnMouseUp(MouseButtonEventArgs e, Action apply)
        {
            if (e == null || !IsInSuggestion(e.OriginalSource as DependencyObject)) return;

            // The combo box puts the clicked suggestion into its text once the event is through.
            AfterInput(e, apply);
        }

        private static void AfterInput(RoutedEventArgs e, Action action)
        {
            var dispatcher = (e.Source as DispatcherObject)?.Dispatcher ?? Dispatcher.CurrentDispatcher;
            dispatcher.BeginInvoke(action, DispatcherPriority.Input);
        }

        private static bool IsInSuggestion(DependencyObject element)
        {
            while (element != null)
            {
                if (element is ComboBoxItem) return true;
                if (element is ComboBox) return false;

                element = element is Visual ? VisualTreeHelper.GetParent(element) : LogicalTreeHelper.GetParent(element);
            }

            return false;
        }
    }
}
