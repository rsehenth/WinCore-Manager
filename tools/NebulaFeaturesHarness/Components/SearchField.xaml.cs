using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Data;

namespace NebulaFeatures.Components;

public partial class SearchField : UserControl
{
    public static readonly DependencyProperty QueryProperty = DependencyProperty.Register(nameof(Query), typeof(string),
        typeof(SearchField), new FrameworkPropertyMetadata("", FrameworkPropertyMetadataOptions.BindsTwoWayByDefault));
    public static readonly DependencyProperty PlaceholderProperty = DependencyProperty.Register(nameof(Placeholder), typeof(string),
        typeof(SearchField), new PropertyMetadata("", (d, e) => ((SearchField)d).Describe((string)e.NewValue)));

    public SearchField()
    {
        InitializeComponent();
        Box.SetBinding(TextBox.TextProperty, new Binding(nameof(Query))
        {
            Source = this, Mode = BindingMode.TwoWay, UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged,
        });
        Box.TextChanged += (_, _) => Hint.Visibility = Box.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    public string Query { get => (string)GetValue(QueryProperty); set => SetValue(QueryProperty, value); }
    public string Placeholder { get => (string)GetValue(PlaceholderProperty); set => SetValue(PlaceholderProperty, value); }

    private void Describe(string text)
    {
        Hint.Text = text;
        AutomationProperties.SetName(Box, text);
    }
}
