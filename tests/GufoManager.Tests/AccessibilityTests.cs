using System.Xml.Linq;

namespace GufoManager.Tests;

/// <summary>
/// 0.16.0: every button a screen reader can reach says what it does. Scans the app's XAML: a button (or toggle,
/// radio, ⓘ, menu item) whose content has no words, only an icon glyph or nothing, must set AutomationProperties.Name.
/// </summary>
public class AccessibilityTests
{
    private static readonly XNamespace Wpf = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";
    private static readonly string[] Clickable = { "Button", "ToggleButton", "RepeatButton", "RadioButton", "CheckBox", "MenuItem", "Hyperlink", "Expander", "TabItem" };

    private static string AppDir()
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d is not null; d = d.Parent)
            if (Directory.Exists(Path.Combine(d.FullName, "src", "GufoManager.App"))) return Path.Combine(d.FullName, "src", "GufoManager.App");
        throw new DirectoryNotFoundException("src/GufoManager.App not found above the test output");
    }

    public static IEnumerable<object[]> XamlFiles() =>
        Directory.GetFiles(AppDir(), "*.xaml", SearchOption.AllDirectories)
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}") && !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}"))
            .Select(f => new object[] { Path.GetFileName(f) });

    /// <summary>Words a reader can say: not empty and not only icon-font glyphs (the private use area).</summary>
    internal static bool HasWords(string? s) =>
        !string.IsNullOrWhiteSpace(s) && s.Any(c => !char.IsWhiteSpace(c) && (c < '' || c > ''));

    private static string? Attr(XElement e, string name) =>
        e.Attributes().FirstOrDefault(a => a.Name.LocalName == name)?.Value;

    /// <summary>
    /// What Windows reads for the element: AutomationProperties.Name, else its Content/Header when that is text or a
    /// single TextBlock (or AccessText, Label) with words. Content inside a panel (an icon and a label side by side,
    /// several lines) is NOT read, as checked with UI Automation in 0.16.0, so it needs AutomationProperties.Name.
    /// </summary>
    internal static bool Named(XElement e)
    {
        if (HasWords(Attr(e, "AutomationProperties.Name"))) return true;
        // a name set with a binding (<AutomationProperties.Name><MultiBinding .../>), or by the More style (0.59.0)
        if (e.Elements().Any(c => c.Name.LocalName == "AutomationProperties.Name")) return true;
        if (Attr(e, "Style") == "{StaticResource More}") return true;
        if (HasWords(Attr(e, "Content")) || HasWords(Attr(e, "Header"))) return true;
        if (e.Nodes().OfType<XText>().Any(t => HasWords(t.Value))) return true;
        // the content: child elements, with <X.Content>/<X.Header> unwrapped and other property elements (ToolTip...) left out
        var content = e.Elements().SelectMany(c =>
            !c.Name.LocalName.Contains('.') ? new[] { c }
            : c.Name.LocalName.EndsWith(".Content") || c.Name.LocalName.EndsWith(".Header") ? c.Elements().ToArray()
            : Array.Empty<XElement>()).ToList();
        if (content.Count != 1) return false;
        var d = content[0];
        if (Attr(d, "Style") is { } st && st.Contains("Icon")) return false;
        return d.Name.LocalName is "TextBlock" or "AccessText" or "Label" &&
               (HasWords(Attr(d, "Text")) || HasWords(Attr(d, "Content")) || d.Nodes().OfType<XText>().Any(t => HasWords(t.Value)) ||
                d.Elements().Any(r => r.Name.LocalName == "Run" && HasWords(Attr(r, "Text"))));
    }

    /// <summary>
    /// 0.59.0: a button with a menu must not set an icon font on itself: its menu inherits the font and shows boxes
    /// instead of words (the "…" menus did, in the first 0.59.0 test copy). Set the font on the icon inside instead.
    /// </summary>
    [Fact]
    public void MenuButtonsDontSetAnIconFont()
    {
        var bad = new List<string>();
        foreach (var path in Directory.GetFiles(AppDir(), "*.xaml", SearchOption.AllDirectories).Where(f => !f.Contains("obj")))
        {
            var doc = XDocument.Parse(File.ReadAllText(path), LoadOptions.SetLineInfo);
            foreach (var style in doc.Descendants().Where(e => e.Name.LocalName == "Style" && Attr(e, "TargetType") == "Button"))
                if (style.Elements().Any(s => s.Name.LocalName == "Setter" && Attr(s, "Property") == "FontFamily"))
                    bad.Add($"{Path.GetFileName(path)}:{((System.Xml.IXmlLineInfo)style).LineNumber} button style {Attr(style, "x:Key") ?? Attr(style, "Key")} sets FontFamily");
            foreach (var b in doc.Descendants().Where(e => e.Name.LocalName == "Button" && Attr(e, "FontFamily") is not null))
                if (b.Elements().Any(c => c.Name.LocalName == "Button.ContextMenu") || Attr(b, "MenuButton.IsEnabled") is not null)
                    bad.Add($"{Path.GetFileName(path)}:{((System.Xml.IXmlLineInfo)b).LineNumber} menu button sets FontFamily");
        }
        Assert.True(bad.Count == 0, string.Join("\n", bad));
    }

    [Theory, MemberData(nameof(XamlFiles))]
    public void EveryButtonHasAName(string file)
    {
        var path = Directory.GetFiles(AppDir(), file, SearchOption.AllDirectories).First(f => !f.Contains("obj"));
        var doc = XDocument.Parse(File.ReadAllText(path), LoadOptions.SetLineInfo);
        var missing = doc.Descendants()
            .Where(e => Clickable.Contains(e.Name.LocalName) && e.Name.Namespace == Wpf)
            .Where(e => !e.Ancestors().Any(a => a.Name.LocalName is "ControlTemplate" or "Setter.Value")) // parts of a template are named by their control
            .Where(e => !Named(e))
            .Select(e => $"{file}:{((System.Xml.IXmlLineInfo)e).LineNumber} <{e.Name.LocalName}> {Attr(e, "Style") ?? ""} {Attr(e, "Command") ?? ""}".TrimEnd())
            .ToList();
        Assert.True(missing.Count == 0, "Buttons without words and without AutomationProperties.Name:\n" + string.Join("\n", missing));
    }

    [Fact]
    public void TheScanItselfWorks()
    {
        Assert.True(Named(XElement.Parse($"<Button xmlns=\"{Wpf}\" Content=\"Save\"/>")));
        Assert.False(Named(XElement.Parse($"<Button xmlns=\"{Wpf}\" Content=\"&#xE946;\"/>")));
        Assert.False(Named(XElement.Parse($"<Button xmlns=\"{Wpf}\" Style=\"{{StaticResource Info}}\" ToolTip=\"Explains\"/>")));
        Assert.True(Named(XElement.Parse($"<Button xmlns=\"{Wpf}\" Style=\"{{StaticResource Info}}\" AutomationProperties.Name=\"About this\"/>")));
        Assert.False(Named(XElement.Parse($"<Button xmlns=\"{Wpf}\"><StackPanel><TextBlock Text=\"&#xE72C;\" Style=\"{{StaticResource Icon}}\"/><TextBlock Text=\"Refresh\"/></StackPanel></Button>"))); // a panel is not read
        Assert.True(Named(XElement.Parse($"<CheckBox xmlns=\"{Wpf}\"><TextBlock Text=\"Show notifications\" TextWrapping=\"Wrap\"/></CheckBox>")));
        Assert.False(Named(XElement.Parse($"<Expander xmlns=\"{Wpf}\"><Expander.Header><WrapPanel><TextBlock Text=\"Updates\"/></WrapPanel></Expander.Header></Expander>")));
        Assert.False(Named(XElement.Parse($"<Button xmlns=\"{Wpf}\"><TextBlock Text=\"&#xE72C;\" Style=\"{{StaticResource Icon}}\"/></Button>")));
        Assert.False(Named(XElement.Parse($"<Button xmlns=\"{Wpf}\"><Button.ToolTip><TextBlock Text=\"Only a tooltip\"/></Button.ToolTip></Button>")));
        Assert.True(Named(XElement.Parse($"<Button xmlns=\"{Wpf}\" Content=\"{{Binding Label}}\"/>")));    }
}

public class AccessibilityInputTests
{
    private static readonly string[] Inputs = { "ComboBox", "TextBox", "PasswordBox", "Slider", "ListBox" };

    /// <summary>Inputs aren't named by what they hold: each needs AutomationProperties.Name or LabeledBy (read-only text boxes too).</summary>
    [Theory, MemberData(nameof(AccessibilityTests.XamlFiles), MemberType = typeof(AccessibilityTests))]
    public void EveryInputHasAName(string file)
    {
        var dir = Path.GetDirectoryName(Directory.GetFiles(AppContext.BaseDirectory, "GufoManager.Tests.dll").First())!;
        string? app = null;
        for (var d = new DirectoryInfo(dir); d is not null && app is null; d = d.Parent)
            if (Directory.Exists(Path.Combine(d.FullName, "src", "GufoManager.App"))) app = Path.Combine(d.FullName, "src", "GufoManager.App");
        var path = Directory.GetFiles(app!, file, SearchOption.AllDirectories).First(f => !f.Contains("obj"));
        var doc = System.Xml.Linq.XDocument.Parse(File.ReadAllText(path), System.Xml.Linq.LoadOptions.SetLineInfo);
        var missing = doc.Descendants()
            .Where(e => Inputs.Contains(e.Name.LocalName))
            .Where(e => !e.Ancestors().Any(a => a.Name.LocalName is "ControlTemplate" or "Setter.Value"))
            .Where(e => !e.Attributes().Any(a => a.Name.LocalName is "AutomationProperties.Name" or "AutomationProperties.LabeledBy" && !string.IsNullOrWhiteSpace(a.Value)))
            .Select(e => $"{file}:{((System.Xml.IXmlLineInfo)e).LineNumber} <{e.Name.LocalName}>")
            .ToList();
        Assert.True(missing.Count == 0, "Inputs without AutomationProperties.Name or LabeledBy:\n" + string.Join("\n", missing));
    }
}
