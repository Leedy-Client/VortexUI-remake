namespace VortexUI.App;

/// <summary>Einstellungen, die nur das Dock hat. Auf dem Mac ist es die einzige Leiste.</summary>
public sealed partial class SettingsPages
{
    private void DockOptions(Form form)
    {
        const SettingsSection section = SettingsSection.Taskbar;
        form.Group("Bewegung");
        form.Toggle("Dock bewegt sich", "Unabhängig von den übrigen Animationen", () => S.Taskbar.Dock.Animate, v => { host.Settings.Update(section, s => s.Taskbar.Dock.Animate = v); window.Reload(); });
        if (S.Taskbar.Dock.Animate)
        {
            form.Slider("Vergrößerung", "So groß wird ein Symbol unter der Maus", 1, 2.4, 0.1, () => S.Taskbar.Dock.Magnify, Set<double>(section, (s, v) => s.Taskbar.Dock.Magnify = v), v => v < 1.05 ? "Aus" : $"{v:0.0}-fach");
            form.Toggle("Hüpfen", "Beim Start eines Programms und wenn es sich meldet", () => S.Taskbar.Dock.Bounce, Set<bool>(section, (s, v) => s.Taskbar.Dock.Bounce = v));
        }

        form.Group("Inhalt");
        form.Toggle("Namen", "Über dem Symbol unter der Maus", () => S.Taskbar.Dock.ShowNames, Set<bool>(section, (s, v) => s.Taskbar.Dock.ShowNames = v));
        form.Toggle("Laufende Programme", "Auch wenn sie nicht angeheftet sind", () => S.Taskbar.Dock.ShowRunning, Set<bool>(section, (s, v) => s.Taskbar.Dock.ShowRunning = v));
        form.Toggle("Downloads und Papierkorb", "Rechtsklick auf Downloads zeigt die neuesten Dateien", () => S.Taskbar.Dock.ShowPlaces, Set<bool>(section, (s, v) => s.Taskbar.Dock.ShowPlaces = v));
    }
}
