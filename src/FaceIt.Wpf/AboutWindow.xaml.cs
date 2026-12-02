using System.Reflection;
using System.Windows;

namespace FaceIt.Wpf;

public partial class AboutWindow : Window
{
    public AboutWindow()
    {
        InitializeComponent();
        var assembly = typeof(AboutWindow).Assembly;
        var author = assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .First(attribute => attribute.Key == "Author").Value;
        var company = assembly.GetCustomAttribute<AssemblyCompanyAttribute>()?.Company;
        Credits.Text = $"Creado por {author} en {company}.";
        ProductVersion.Text = $"Versión {assembly.GetName().Version?.ToString(3)}";
    }
}
