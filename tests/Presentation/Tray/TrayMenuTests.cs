using System.Windows.Controls;
using System.Windows.Media;
using DaywardGallery.Presentation.Tray;

namespace DaywardGallery.Tests.Presentation.Tray;

[TestClass]
public class TrayMenuTests
{
    // WPF shares the XAML resource package across the theme cases.
    /// <summary>
    /// Verifies tray menu colors and icon alignment across Fluent themes.
    /// </summary>
    [DoNotParallelize]
    [STATestMethod]
    [DataRow("Light")]
    [DataRow("Dark")]
    [DataRow("HC")]
    public void TrayRowsUseFluentColorsAndKeepIconsCentered(string mode)
    {
        // The test runs without App.xaml. Supply the theme before any menu-specific resources.
        var uri = new Uri($"/PresentationFramework.Fluent;component/Themes/Fluent.{mode}.xaml", UriKind.Relative);
        var theme = (ResourceDictionary)Application.LoadComponent(uri);
        foreach (var scale in new[] { 1.0, 1.25, 1.5, 1.75, 2.0 })
        {
            CheckMenu(theme, scale);
        }
    }

    /// <summary>
    /// Checks the rendered menu rows for the selected theme.
    /// </summary>
    private static void CheckMenu(ResourceDictionary theme, double scale)
    {
        var menu = new TrayMenu { DataContext = new { GalleryMenuText = "_Open gallery" } };
        menu.Resources.MergedDictionaries.Insert(0, theme);
        VisualTreeHelper.SetRootDpi(menu, new DpiScale(scale, scale));
        menu.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        menu.Arrange(new Rect(menu.DesiredSize));
        menu.UpdateLayout();

        var rows = menu.Items.OfType<MenuItem>().ToArray();
        var refresh = rows.Single(item => item.Header as string == "_Refresh");
        Assert.AreEqual("Refresh", refresh.GetBindingExpression(MenuItem.CommandProperty)?.ParentBinding.Path.Path);
        Assert.IsFalse(rows.Any(item => item.Header as string == "Check _Bing now"));
        var more = rows.Single(item => item.Header as string == "_More");
        Assert.HasCount(2, more.Items);
        var folder = (MenuItem)more.Items[0];
        var about = (MenuItem)more.Items[1];
        Assert.AreEqual("OpenFolder", folder.GetBindingExpression(MenuItem.CommandProperty)?.ParentBinding.Path.Path);
        Assert.AreEqual("About", about.GetBindingExpression(MenuItem.CommandProperty)?.ParentBinding.Path.Path);
        var exit = rows.Single(item => item.Header as string == "E_xit");
        var exitIcon = (TextBlock)exit.Icon;
        var text = (SolidColorBrush)theme["TextFillColorPrimaryBrush"];
        Assert.AreEqual(text.Color, ((SolidColorBrush)exit.Foreground).Color);
        Assert.AreEqual(text.Color, ((SolidColorBrush)exitIcon.Foreground).Color);
        var center = IconCenter(exit);
        Assert.IsTrue(exitIcon.ActualHeight > 0);
        foreach (var row in rows.Where(row => row != exit))
        {
            Assert.AreEqual(row.ActualHeight, exit.ActualHeight, 1 / scale);
            Assert.IsTrue(exitIcon.ActualHeight < ((TextBlock)row.Icon).ActualHeight);
            var other = IconCenter(row);
            Assert.AreEqual(other.X, center.X, 1 / scale);
            Assert.AreEqual(other.Y, center.Y, 1 / scale);
        }
    }

    /// <summary>
    /// Calculates the icon center for comparison with its menu row.
    /// </summary>
    private static Point IconCenter(MenuItem item)
    {
        var icon = (TextBlock)item.Icon;
        return icon.TranslatePoint(new Point(icon.ActualWidth / 2, icon.ActualHeight / 2), item);
    }
}
