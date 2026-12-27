using System.Fabric;
using Models;

namespace Common;

/// <summary>Tekući slot. Trajanje T čita iz Config/Settings.xml (sekcija World),
/// a vrijednost za sve servise postavlja ApplicationManifest (parametar SlotSeconds).</summary>
public sealed class SlotClock
{
    public int SlotSeconds { get; }

    public SlotClock(ServiceContext context)
    {
        var settings = context.CodePackageActivationContext
            .GetConfigurationPackageObject("Config").Settings;

        SlotSeconds = settings.Sections.Contains("World")
            && int.TryParse(settings.Sections["World"].Parameters["SlotSeconds"].Value, out var t)
            && t > 0 ? t : 60;
    }

    public long Current => World.SlotOf(DateTimeOffset.UtcNow, SlotSeconds);

    public double SecondsUntil(long slot) =>
        slot * SlotSeconds - DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() / 1000.0;
}
