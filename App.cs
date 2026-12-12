using System;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace ShoeStore;

public class App : Application
{
    [STAThread]
    public static void Main(string[] args)
    {
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("ru-RU");
        var app = new App();
        app.DispatcherUnhandledException += (_, e) =>
        {
            Ui.Error(e.Exception);
            e.Handled = true;
        };
        try
        {
            using var db = new Db();
            var window = new ShopWindow(db);
            if (Array.IndexOf(args,"--report") >= 0)
                Report.Generate(db,window);
            else
                app.Run(window);
        }
        catch (Exception ex)
        {
            Ui.Error(ex);
        }
    }
}

internal static class Ui
{
    public static readonly Brush Secondary = Brushes.Chartreuse;
    public static readonly Brush Accent = Brushes.MediumSpringGreen;
    public static string Images => Path.Combine(AppContext.BaseDirectory, "Images");
    public static void Setup(Window window, string title, int width, int height)
    {
        window.Title = title + " — ООО «Обувь»";
        window.Width = width;
        window.Height = Math.Min(height, SystemParameters.WorkArea.Height);
        window.MinWidth = Math.Min(width, 620);
        window.MinHeight = Math.Min(window.Height, 440);
        window.FontFamily = new FontFamily("Times New Roman");
        window.FontSize = 17;
        window.Background = Brushes.White;
        window.Icon = Picture("Icon.ico");
        window.WindowStartupLocation = WindowStartupLocation.CenterScreen;
    }
    public static BitmapSource Picture(string file)
    {
        var path = Path.Combine(Images, Path.GetFileName(file));
        if (!File.Exists(path))
            path = Path.Combine(Images, "picture.png");
        using var stream = File.OpenRead(path);
        var image = BitmapFrame.Create(stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
        image.Freeze();
        return image;
    }
    public static Button Button(string title, Action run, bool accent = false)
    {
        var button = new Button { Content = title, Margin = new Thickness(4), Padding = new Thickness(12,5,12,5),
            Background = accent ? Accent : Brushes.White };
        button.Click += (_, _) => run();
        return button;
    }
    public static TextBlock Text(string text, double size = 17) => new()
    {
        Text = text, FontSize = size, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center
    };
    public static void Field(Panel panel, string caption, Control input)
    {
        var label = new Label { Content = caption, Target = input, Padding = new Thickness(0,7,0,2) };
        panel.Children.Add(label);
        panel.Children.Add(input);
    }
    public static void Error(Exception e) => MessageBox.Show(e.Message + "\nПроверьте введённые данные и доступ к папке приложения.", "Ошибка", MessageBoxButton.OK, MessageBoxImage.Error);
    public static void Notice(string info) => MessageBox.Show(info, "Информация", MessageBoxButton.OK, MessageBoxImage.Information);
    public static bool Confirm(string question) => MessageBox.Show(question, "Подтверждение удаления", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) == MessageBoxResult.Yes;
}
