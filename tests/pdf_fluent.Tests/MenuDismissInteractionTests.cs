using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.VisualTree;
using pdf_fluent.ViewModels;
using pdf_fluent.Views;
using Xunit;
using static pdf_fluent.Tests.PdfTestHelpers;

namespace pdf_fluent.Tests;

public sealed class MenuDismissInteractionTests
{
    [AvaloniaTheory]
    [InlineData("MoreToolsButton", "SearchButton")]
    [InlineData("MoreToolsButton", "PageJumpTextBox")]
    [InlineData("MoreToolsButton", "SearchTextBox")]
    [InlineData("MoreToolsButton", "MoreToolsButton")]
    [InlineData("MoreToolsButton", "MoreActionsButton")]
    [InlineData("MoreActionsButton", "SearchButton")]
    [InlineData("MoreActionsButton", "SearchTextBox")]
    [InlineData("MoreActionsButton", "TableOfContentsButton")]
    [InlineData("MoreActionsButton", "MoreActionsButton")]
    public async Task OutsideClickClosesMenuAndActivatesItsTargetImmediately(string menuName, string targetName)
    {
        using var service = new FakePdfDocumentService(3);
        using var document = new DocumentTabViewModel("unused.pdf", service);
        using var main = new MainViewModel();
        await document.LoadAsync();
        main.OpenDocuments.Add(document);
        main.SelectedDocument = document;
        var window = new MainWindow { DataContext = main };
        try
        {
            window.Show();
            if (targetName == "SearchTextBox") document.ShowSearch();
            window.UpdateLayout();
            var menuButton = Named<Button>(window, menuName);
            var flyout = Assert.IsAssignableFrom<MenuFlyout>(menuButton.Flyout);
            Click(window, menuButton);
            Assert.True(flyout.IsOpen);
            var presenter = flyout.Items.OfType<MenuItem>().First().GetVisualAncestors().OfType<MenuFlyoutPresenter>().Single();
            Assert.Equal(-1, presenter.SelectedIndex);
            window.UpdateLayout();

            var search = Named<Button>(window, "SearchButton");
            window.MouseMove(Center(search, window));
            Assert.True(search.IsPointerOver);
            Assert.Equal(Color.Parse("#0E0F172A"),
                Assert.IsAssignableFrom<ISolidColorBrush>(Named<ContentPresenter>(search, "PART_ContentPresenter").Background).Color);
            var hit = Assert.IsAssignableFrom<Control>(window.InputHitTest(Center(search, window)));
            Assert.True(ReferenceEquals(hit, search) || search.IsVisualAncestorOf(hit));
            Assert.NotNull(search.Cursor);
            Assert.Same(search.Cursor, hit.Cursor);
            Assert.True(flyout.IsOpen); // Hovering a different tool must not dismiss the menu.

            var target = Named<Control>(window, targetName);
            Click(window, target);
            Assert.False(flyout.IsOpen);
            if (targetName == "SearchButton") Assert.True(document.IsSearchPanelVisible);
            else if (targetName is "PageJumpTextBox" or "SearchTextBox") Assert.True(target.IsFocused);
            else if (targetName == "TableOfContentsButton") Assert.True(document.IsTableOfContentsOpen);
            else if (targetName != menuName) Assert.True(Assert.IsAssignableFrom<MenuFlyout>(((Button)target).Flyout).IsOpen);
        }
        finally { window.Close(); }
    }

    [AvaloniaTheory]
    [InlineData("MoreToolsButton")]
    [InlineData("MoreActionsButton")]
    public async Task DismissOverlayCoversOnlyThePdfViewportAndConsumesTheFirstPageClick(string menuName)
    {
        using var service = new FakePdfDocumentService(3);
        using var document = new DocumentTabViewModel("unused.pdf", service);
        using var main = new MainViewModel();
        await document.LoadAsync();
        main.OpenDocuments.Add(document);
        main.SelectedDocument = document;
        var window = new MainWindow { DataContext = main };
        try
        {
            window.Show();
            window.UpdateLayout();
            var reader = window.GetVisualDescendants().OfType<PdfDocumentView>().Single();
            var viewport = Named<Grid>(reader, "DocumentViewport");
            var menu = Assert.IsAssignableFrom<MenuFlyout>(Named<Button>(window, menuName).Flyout);
            int pagePresses = 0;
            reader.DocumentScroller.AddHandler(InputElement.PointerPressedEvent, (_, _) => pagePresses++, RoutingStrategies.Tunnel, handledEventsToo: true);
            Click(window, Named<Button>(window, menuName));
            window.UpdateLayout();
            var overlay = Named<Border>(viewport, "MenuDismissOverlay");
            Assert.Equal(viewport.Bounds.Size, overlay.Bounds.Size);
            window.Width -= 80;
            window.UpdateLayout();
            Assert.Equal(viewport.Bounds.Size, overlay.Bounds.Size);
            Point point = Center(viewport, window);
            Assert.Same(overlay, window.InputHitTest(point));
            window.MouseDown(point, MouseButton.Left);
            window.MouseUp(point, MouseButton.Left);
            Assert.False(menu.IsOpen);
            Assert.Equal(0, pagePresses);
            Assert.DoesNotContain(viewport.Children, child => child.Name == "MenuDismissOverlay");
            window.MouseDown(point, MouseButton.Left);
            window.MouseUp(point, MouseButton.Left);
            Assert.Equal(1, pagePresses);

            Click(window, Named<Button>(window, menuName));
            window.UpdateLayout();
            Assert.Single(viewport.Children, child => child.Name == "MenuDismissOverlay");
            window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
            Assert.False(menu.IsOpen);
            Assert.DoesNotContain(viewport.Children, child => child.Name == "MenuDismissOverlay");
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void TopRightMenuOnHomeAlsoLeavesNavigationInteractive()
    {
        using var main = new MainViewModel();
        var window = new MainWindow { DataContext = main };
        try
        {
            window.Show();
            window.UpdateLayout();
            var menu = Assert.IsAssignableFrom<MenuFlyout>(Named<Button>(window, "MoreActionsButton").Flyout);
            Click(window, Named<Button>(window, "MoreActionsButton"));
            window.UpdateLayout();
            var settings = Named<Control>(window, "SettingsNavButton");
            window.MouseMove(Center(settings, window));
            Assert.True(settings.IsPointerOver);
            Assert.True(menu.IsOpen);
            Click(window, settings);
            Assert.False(menu.IsOpen);
            Assert.True(main.IsSettingsSelected);
        }
        finally { window.Close(); }
    }
}
