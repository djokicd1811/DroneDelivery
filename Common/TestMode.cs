using System.Fabric;

namespace Common;

/// <summary>Testni režim (namjerni otkazi), parametar TestMode u ApplicationParameters.</summary>
public static class TestMode
{
    public static bool IsEnabled(ServiceContext context)
    {
        var settings = context.CodePackageActivationContext
            .GetConfigurationPackageObject("Config").Settings;

        return settings.Sections.Contains("Test")
            && bool.TryParse(settings.Sections["Test"].Parameters["TestMode"].Value, out var on)
            && on;
    }
}
