using System.Windows;
using System.Windows.Controls;
using HeapTrail.Core;
namespace HeapTrail.App;

public sealed class ExportWindow : Window
{
    private readonly CheckBox types = new() { Content = "Include type and module names", IsChecked = true };
    private readonly CheckBox notes = new() { Content = "Include investigation notes", IsChecked = false };
    private readonly CheckBox trail = new() { Content = "Include the selected reference path (type names)", IsChecked = false };
    public ReportOptions Options => new(types.IsChecked == true, notes.IsChecked == true, trail.IsChecked == true);
    public ExportWindow()
    {
        SetResourceReference(StyleProperty, typeof(Window));
        Title = "Export a local report"; Width = 490; Height = 355; ResizeMode = ResizeMode.NoResize; WindowStartupLocation = WindowStartupLocation.CenterOwner;
        var panel = new StackPanel { Margin = new Thickness(24) }; Content = panel;
        panel.Children.Add(new TextBlock { Text = "Choose what to include", FontSize = 22, Margin = new Thickness(0, 0, 0, 12) });
        panel.Children.Add(new TextBlock { Text = "Names and notes can contain private details. Snapshot file paths, object addresses and field values are not added to reports.", Margin = new Thickness(0, 0, 0, 14) });
        panel.Children.Add(types); panel.Children.Add(notes); panel.Children.Add(trail);
        var button = new Button { Content = "Continue to save…", Margin = new Thickness(0, 22, 0, 0), IsDefault = true }; button.Click += (_, _) => DialogResult = true; panel.Children.Add(button);
    }
}
