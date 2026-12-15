using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

namespace BusinessLite.Wpf;

// UI preference only: never changes business culture, numbers, passwords,
// persisted data, role checks or licence decisions.
internal static class ShopUi
{
    private static string? preference;
    internal static bool Hindi { get; private set; }

    internal static void Initialize(string folder)
    {
        preference = Path.Combine(folder, "ui-language.txt");
        Hindi = false;
        try
        {
            if (File.Exists(preference) && new FileInfo(preference).Length <= 8)
                Hindi = File.ReadAllText(preference).Trim() == "hi";
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    internal static bool SelectLanguage(bool hindi)
    {
        Hindi = hindi;
        if (preference is null) return false;
        string temp = preference + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temp, hindi ? "hi" : "en");
            File.Move(temp, preference, overwrite: true);
            return true;
        }
        catch (IOException) { return false; }
        catch (UnauthorizedAccessException) { return false; }
        finally
        {
            try { File.Delete(temp); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    internal static string Text(string english, string hindi) => Hindi ? hindi : english;

    // Native Windows pictograms with accessible text. No external image
    // requests, decoded bitmaps, or changes to the button's command.
    internal static void Action(Button button, string english, string hindi, string glyph, double height = 44)
    {
        string label = Text(english, hindi);
        button.Content = label;
        button.Tag = glyph;
        button.ContentTemplate = (DataTemplate)button.FindResource("ShopActionTemplate");
        button.MinHeight = height;
        button.FontSize = 16;
        AutomationProperties.SetName(button, label);
    }
}
