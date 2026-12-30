using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;

namespace CompInfo.Wpf
{
    // A two-column form (FieldTable of SystemPages.cs on WinForms): grey labels on the left, fields on the right,
    // every row of the same height; a row can be hidden with its label. A click on a label puts the cursor in its field.
    public class FormGrid : Grid
    {
        readonly Dictionary<UIElement, TextBlock> labels = new Dictionary<UIElement, TextBlock>();
        readonly Dictionary<UIElement, UIElement> boxes = new Dictionary<UIElement, UIElement>();

        // A field as wide as maxWidth that narrows with the window. A fixed Width would be cut off in a narrow window,
        // and Stretch with MaxWidth would centre it: a column with MaxWidth keeps it on the left.
        public void Add(string label, FrameworkElement field, double maxWidth)
        {
            var box = new Grid();
            box.ColumnDefinitions.Add(new ColumnDefinition { MaxWidth = maxWidth });
            field.HorizontalAlignment = HorizontalAlignment.Stretch;
            box.Children.Add(field);
            Add(label, box);
            box.HorizontalAlignment = HorizontalAlignment.Stretch;
            boxes[field] = box;
            labels[box].MouseLeftButtonDown += delegate { field.Focus(); };
        }

        public FormGrid()
        {
            ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            ColumnDefinitions.Add(new ColumnDefinition());
        }

        public void Add(string label, FrameworkElement field)
        {
            int row = RowDefinitions.Count;
            RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto, MinHeight = 40 });
            var l = new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 4, 18, 4) };
            l.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
            l.MouseLeftButtonDown += delegate { field.Focus(); };
            field.VerticalAlignment = VerticalAlignment.Center;
            if (field.HorizontalAlignment == HorizontalAlignment.Stretch && !(field is TextBlock)) field.HorizontalAlignment = HorizontalAlignment.Left;
            field.Margin = new Thickness(0, 4, 0, 4);
            SetRow(l, row);
            SetRow(field, row);
            SetColumn(field, 1);
            Children.Add(l);
            Children.Add(field);
            labels[field] = l;
        }

        // Room for this label even while its row is hidden: the fields do not move aside when the row appears.
        public void ReserveLabel(string label)
        {
            Children.Add(new TextBlock { Text = label, Height = 0, Visibility = Visibility.Hidden, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 0, 18, 0) });
        }

        // A field with more lines under its first one, this high: the label stays beside the first; a click on it goes to the input.
        public void LabelFirstLine(UIElement field, double height, UIElement input)
        {
            TextBlock l = labels[field];
            l.VerticalAlignment = VerticalAlignment.Top;
            l.Margin = new Thickness(0, 4 + (height - 18) / 2, 18, 4);
            l.MouseLeftButtonDown += delegate { input.Focus(); };
        }

        public void Show(UIElement field, bool visible)
        {
            UIElement box;
            if (boxes.TryGetValue(field, out box)) field = box;
            Visibility v = visible ? Visibility.Visible : Visibility.Collapsed;
            field.Visibility = v;
            TextBlock l;
            if (labels.TryGetValue(field, out l)) l.Visibility = v;
            // a hidden row takes no room
            int row = GetRow(field);
            if (row < RowDefinitions.Count) RowDefinitions[row].MinHeight = visible ? 40 : 0;
        }
    }

    public static class Marks
    {
        // A value with coloured marks after it, in the place of the value in its grid.
        public static void Add(Grid grid, TextBox value, List<ValueMark> marks)
        {
            if (marks.Count == 0) return;
            grid.Children.Remove(value);
            var cell = new WrapPanel { VerticalAlignment = value.VerticalAlignment };
            Grid.SetRow(cell, Grid.GetRow(value));
            Grid.SetColumn(cell, Grid.GetColumn(value));
            Thickness m = value.Margin;
            value.Margin = new Thickness(m.Left, m.Top, 10, m.Bottom);
            value.VerticalAlignment = VerticalAlignment.Center;
            cell.Children.Add(value);
            foreach (ValueMark mark in marks)
            {
                var pill = new Border { Child = new TextBlock { Text = mark.Text }, Tag = mark.Kind, ToolTip = mark.Tip, Margin = new Thickness(0, 2, 8, 2) };
                pill.SetResourceReference(FrameworkElement.StyleProperty, "Pill");
                cell.Children.Add(pill);
            }
            grid.Children.Add(cell);
        }
    }

    public static class AdminGlyph
    {
        // A button of a system change (AdminPrimary of Ui.cs): the shield — Windows will ask for administrator rights;
        // the shield with a check — this copy already has them.
        public static void Label(Button b, string text)
        {
            bool admin = PowerShell.IsAdministrator();
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            var shield = new Grid { Margin = new Thickness(0, 1, 8, 0), VerticalAlignment = VerticalAlignment.Center };
            shield.Children.Add(Glyph.Block(Glyph.Shield, 15, null));
            if (admin)
            {
                var check = Glyph.Block(Glyph.Check, 8, null);
                check.HorizontalAlignment = HorizontalAlignment.Center;
                check.FontWeight = FontWeights.Bold;
                shield.Children.Add(check);
            }
            row.Children.Add(shield);
            row.Children.Add(new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center });
            b.Content = row;
            System.Windows.Automation.AutomationProperties.SetName(b, text);
        }
    }

    public static class WifiSettings
    {
        // The page of Windows with the WiFi switch.
        public static void Open()
        {
            try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("ms-settings:network-wifi") { UseShellExecute = true }); }
            catch (System.Exception) { }
        }
    }

    // An item of a drop-down list with its value.
    public class Choice
    {
        public string Text;
        public object Value;
        public override string ToString() { return Text; }
    }
}
