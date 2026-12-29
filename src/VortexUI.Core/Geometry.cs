namespace VortexUI.Core;

public readonly record struct Box(double X, double Y, double Width, double Height)
{
    public double Right => X + Width;
    public double Bottom => Y + Height;
    public double CenterX => X + Width / 2;
    public double CenterY => Y + Height / 2;

    public Box ClampInto(Box area)
    {
        var w = Math.Min(Width, area.Width);
        var h = Math.Min(Height, area.Height);
        return new(
            Math.Clamp(X, area.X, Math.Max(area.X, area.Right - w)),
            Math.Clamp(Y, area.Y, Math.Max(area.Y, area.Bottom - h)), w, h);
    }

    public bool Intersects(Box other) =>
        X < other.Right && Right > other.X && Y < other.Bottom && Bottom > other.Y;

    /// <summary>Was unter einem Streifen am oberen Rand übrig bleibt.</summary>
    public Box Below(double height) => this with { Y = Y + height, Height = Math.Max(0, Height - height) };
}

/// <summary>Rechnet Widget-Positionen auf andere Auflösungen um und richtet beim Ziehen aus.</summary>
/// <summary>Lage eines Bildes oder Videos auf dem Monitor. Gilt für Standbilder und Videos gleichermaßen.</summary>
public static class WallpaperMath
{
    /// <param name="focusX">0 zeigt bei Überstand den linken Rand, 1 den rechten.</param>
    public static Box Place(double sourceWidth, double sourceHeight, double width, double height, WallpaperFit fit, double zoom, double focusX, double focusY)
    {
        if (sourceWidth <= 0 || sourceHeight <= 0) return new(0, 0, width, height);
        double sx = width / sourceWidth, sy = height / sourceHeight;
        (sx, sy) = fit switch
        {
            WallpaperFit.Fit => (Math.Min(sx, sy), Math.Min(sx, sy)),
            WallpaperFit.Stretch => (sx, sy),
            WallpaperFit.Center => (1, 1),
            _ => (Math.Max(sx, sy), Math.Max(sx, sy)),
        };
        double w = sourceWidth * sx * zoom, h = sourceHeight * sy * zoom;
        // Überstand richtet sich nach dem Bildmittelpunkt des Benutzers, freie Ränder werden immer gleich verteilt.
        return new(w > width ? (width - w) * focusX : (width - w) / 2, h > height ? (height - h) * focusY : (height - h) / 2, w, h);
    }
}

public static class LayoutMath
{
    /// <summary>Größte Fläche im gegebenen Seitenverhältnis, die keines der Hindernisse berührt. Null, wenn sie kleiner als die Mindestbreite wäre.</summary>
    public static Box? LargestFree(IReadOnlyList<Box> obstacles, Box area, double ratio, double gap, double minWidth)
    {
        Box? best = null;
        // Jede größte Fläche lässt sich bis zu einem Hindernis oder dem Rand nach links oben schieben, daher genügen diese Startpunkte.
        var xs = obstacles.Select(o => o.Right + gap).Append(area.X + gap).Where(x => x >= area.X && x < area.Right).Distinct().ToList();
        var ys = obstacles.Select(o => o.Bottom + gap).Append(area.Y + gap).Where(y => y >= area.Y && y < area.Bottom).Distinct().ToList();
        foreach (var x in xs)
            foreach (var y in ys)
            {
                var most = Math.Min(area.Right - gap - x, (area.Bottom - gap - y) * ratio);
                for (var w = most; w >= Math.Max(minWidth, (best?.Width ?? 0) + 1); w -= 10)
                {
                    var box = new Box(x, y, w, w / ratio);
                    if (obstacles.Any(o => o.X < box.Right + gap && o.Right > box.X - gap + 0.5 && o.Y < box.Bottom + gap && o.Bottom > box.Y - gap + 0.5)) continue;
                    best = box;
                    break;
                }
            }
        return best;
    }
    /// <summary>
    /// Behält den Abstand zu der Kante bei, an der ein Widget liegt: Elemente im rechten Drittel bleiben rechts,
    /// mittige bleiben mittig. So übersteht ein Layout den Wechsel von 2560×1440 auf 1920×1080.
    /// </summary>
    public static Box Resolve(WidgetInstance widget, double areaWidth, double areaHeight) => Resolve(widget, areaWidth, areaHeight, widget.Width, widget.Height);

    private static Box Resolve(WidgetInstance widget, double areaWidth, double areaHeight, double width, double height)
    {
        var x = Anchor(widget.X, widget.Width, width, widget.RefWidth, areaWidth);
        var y = Anchor(widget.Y, widget.Height, height, widget.RefHeight, areaHeight);
        return new Box(x, y, width, height).ClampInto(new Box(0, 0, areaWidth, areaHeight));
    }

    private static double Anchor(double pos, double size, double shown, double reference, double actual)
    {
        if (reference <= 0 || Math.Abs(reference - actual) < 0.5) return pos;
        var center = pos + size / 2;
        if (center < reference / 3) return pos;
        if (center > reference * 2 / 3) return actual - (reference - pos - size) - shown;
        return actual / 2 + (center - reference / 2) - shown / 2;
    }

    /// <summary>
    /// Ordnet alle Widgets eines Monitors an. Was durch eine andere Auflösung oder Leiste aufeinander rutschen würde,
    /// weicht auf den nächsten freien Platz aus. Selbst gewählte Überlappungen bleiben, solange die Fläche dieselbe ist.
    /// Passen auf einem kleinen Bildschirm nicht alle nebeneinander, schrumpfen sie gemeinsam.
    /// </summary>
    /// <param name="least">Kleinste brauchbare Größe eines Widgets. Ohne Angabe behält jedes seine Größe.</param>
    public static List<Box> Arrange(IReadOnlyList<WidgetInstance> widgets, double areaWidth, double areaHeight, Box free, Func<WidgetInstance, (double Width, double Height)>? least = null)
    {
        for (var size = 1.0; ; size -= 0.1)
        {
            var (placed, crowded) = (new List<Box>(widgets.Count), false);
            foreach (var widget in widgets)
            {
                var foreign = Math.Abs(widget.RefWidth - areaWidth) > 0.5 || Math.Abs(widget.RefHeight - areaHeight) > 0.5;
                var (w, h) = foreign && least?.Invoke(widget) is { } min
                    ? (Math.Min(widget.Width, Math.Max(min.Width, widget.Width * size)), Math.Min(widget.Height, Math.Max(min.Height, widget.Height * size))) : (widget.Width, widget.Height);
                var wanted = Resolve(widget, areaWidth, areaHeight, w, h);
                var box = wanted.ClampInto(free);
                if ((foreign || box != wanted) && placed.Any(p => p.Intersects(box)))
                {
                    if (Nearest(box, placed, free) is { } other) box = other; else crowded = true;
                }
                placed.Add(box);
            }
            if (!crowded || least is null || size < 0.55) return placed;
        }
    }

    private static Box? Nearest(Box wanted, List<Box> occupied, Box free, double gap = 20)
    {
        // Sinnvolle Plätze liegen bündig neben bereits belegten Flächen oder am Rand.
        var xs = new List<double> { wanted.X, free.X + gap, free.Right - gap - wanted.Width };
        var ys = new List<double> { wanted.Y, free.Y + gap, free.Bottom - gap - wanted.Height };
        foreach (var o in occupied)
        {
            xs.AddRange([o.X, o.Right + gap, o.X - gap - wanted.Width]);
            ys.AddRange([o.Y, o.Bottom + gap, o.Y - gap - wanted.Height]);
        }
        Box? best = null;
        var bestDistance = double.MaxValue;
        foreach (var x in xs)
            foreach (var y in ys)
            {
                var candidate = wanted with { X = x, Y = y };
                if (candidate.ClampInto(free) != candidate || occupied.Any(o => o.Intersects(candidate))) continue;
                var distance = Math.Abs(x - wanted.X) + Math.Abs(y - wanted.Y);
                if (distance < bestDistance) (best, bestDistance) = (candidate, distance);
            }
        return best;
    }

    public static Box Snap(Box moving, IEnumerable<Box> others, Box area, double threshold = 9, double margin = 20)
    {
        double dx = 0, dy = 0, bestX = threshold, bestY = threshold;

        void TryX(double from, double to) { var d = to - from; if (Math.Abs(d) < bestX) { bestX = Math.Abs(d); dx = d; } }
        void TryY(double from, double to) { var d = to - from; if (Math.Abs(d) < bestY) { bestY = Math.Abs(d); dy = d; } }

        TryX(moving.X, area.X + margin); TryX(moving.Right, area.Right - margin); TryX(moving.CenterX, area.CenterX);
        TryY(moving.Y, area.Y + margin); TryY(moving.Bottom, area.Bottom - margin); TryY(moving.CenterY, area.CenterY);
        foreach (var o in others)
        {
            TryX(moving.X, o.X); TryX(moving.Right, o.Right); TryX(moving.X, o.Right + margin); TryX(moving.Right, o.X - margin);
            TryY(moving.Y, o.Y); TryY(moving.Bottom, o.Bottom); TryY(moving.Y, o.Bottom + margin); TryY(moving.Bottom, o.Y - margin);
        }
        return moving with { X = moving.X + dx, Y = moving.Y + dy };
    }

    /// <summary>Sucht einen freien Platz für ein neues Widget. Findet sich keiner, wird leicht versetzt zur Mitte platziert.</summary>
    public static Box FindFreeSpot(double width, double height, IReadOnlyCollection<Box> occupied, Box area, double margin = 20)
    {
        const double step = 40;
        for (var y = area.Y + margin; y + height + margin <= area.Bottom; y += step)
            for (var x = area.X + margin; x + width + margin <= area.Right; x += step)
            {
                var candidate = new Box(x, y, width, height);
                if (!occupied.Any(o => o.Intersects(candidate))) return candidate;
            }
        var offset = occupied.Count % 8 * 24;
        return new Box(area.CenterX - width / 2 + offset, area.CenterY - height / 2 + offset, width, height).ClampInto(area);
    }
}

public static class Placement
{
    public const double TopBarHeight = 32;

    /// <summary>
    /// Die obere Leiste übernimmt Aussehen und Status von der Taskleiste, liegt aber immer bündig am oberen Rand.
    /// Sie hält keinen Platz frei, sondern weicht den Fenstern aus.
    /// </summary>
    public static TaskbarSettings TopBar(TaskbarSettings bar) => new()
    {
        Edge = DockEdge.Top, Size = TopBarHeight, Margin = 0, AutoHide = true, Style = bar.Style, Opacity = bar.Opacity, Brand = bar.Brand,
        ShowTray = bar.ShowTray, ShowNetwork = bar.ShowNetwork, ShowVolume = bar.ShowVolume, ShowBattery = bar.ShowBattery,
        ShowNotifications = bar.ShowNotifications, ShowClock = bar.ShowClock, ShowSeconds = bar.ShowSeconds,
    };

    public static bool IsVertical(TaskbarSettings bar) =>
        bar.Edge is DockEdge.Left or DockEdge.Right || bar.Edge == DockEdge.Free && bar.FreeVertical;

    /// <summary>Rechteck der Taskleiste (DIP) innerhalb eines Monitors.</summary>
    public static Box Taskbar(TaskbarSettings bar, Box monitor, double contentLength)
    {
        var vertical = IsVertical(bar);
        var margin = bar.Edge == DockEdge.Free ? 0 : bar.Margin;
        var available = (vertical ? monitor.Height : monitor.Width) - 2 * margin;
        var dock = bar.Kind == BarKind.Dock;
        var length = dock || bar.FitToContent || bar.Edge == DockEdge.Free ? Math.Clamp(contentLength, Math.Min(dock ? bar.Size : 200, available), available) : available;
        var along = (vertical ? monitor.Y : monitor.X) + margin + (available - length) / 2;

        return bar.Edge switch
        {
            DockEdge.Bottom => new(along, monitor.Bottom - margin - bar.Size, length, bar.Size),
            DockEdge.Top => new(along, monitor.Y + margin, length, bar.Size),
            DockEdge.Left => new(monitor.X + margin, along, bar.Size, length),
            DockEdge.Right => new(monitor.Right - margin - bar.Size, along, bar.Size, length),
            _ => (vertical
                ? new Box(monitor.X + bar.FreeX, monitor.Y + bar.FreeY, bar.Size, length)
                : new Box(monitor.X + bar.FreeX, monitor.Y + bar.FreeY, length, bar.Size)).ClampInto(monitor),
        };
    }

    /// <summary>Platz (DIP), den die Leiste an ihrer Kante für maximierte Fenster freihält.</summary>
    public static double ReservedThickness(TaskbarSettings bar) =>
        bar is { ReserveSpace: true, AutoHide: false } && bar.Edge != DockEdge.Free ? bar.Size + 2 * bar.Margin : 0;

    /// <summary>Monitorfläche abzüglich der VortexUI-Leiste.</summary>
    public static Box FreeArea(TaskbarSettings bar, Box monitor)
    {
        var t = ReservedThickness(bar);
        return bar.Edge switch
        {
            DockEdge.Bottom => monitor with { Height = monitor.Height - t },
            DockEdge.Top => monitor with { Y = monitor.Y + t, Height = monitor.Height - t },
            DockEdge.Left => monitor with { X = monitor.X + t, Width = monitor.Width - t },
            DockEdge.Right => monitor with { Width = monitor.Width - t },
            _ => monitor,
        };
    }

    public static Box StartMenu(StartMenuSettings menu, DockEdge barEdge, Box area, double gap = 12)
    {
        var w = Math.Min(menu.Width, area.Width - 2 * gap);
        var h = Math.Min(menu.Height, area.Height - 2 * gap);
        var left = area.X + gap;
        var right = area.Right - gap - w;
        var top = area.Y + gap;
        var bottom = area.Bottom - gap - h;
        var midX = area.CenterX - w / 2;
        var midY = area.CenterY - h / 2;
        // Links/Rechts wächst das Menü aus der Ecke, in der auch die Leiste sitzt.
        var sideY = barEdge == DockEdge.Top ? top : bottom;

        var box = menu.Position switch
        {
            MenuPosition.Left => new Box(left, sideY, w, h),
            MenuPosition.Right => new Box(right, sideY, w, h),
            MenuPosition.Top => new Box(midX, top, w, h),
            MenuPosition.Bottom => new Box(midX, bottom, w, h),
            MenuPosition.Free => new Box(area.X + menu.FreeX, area.Y + menu.FreeY, w, h),
            _ => new Box(midX, midY, w, h),
        };
        return box.ClampInto(area);
    }

    /// <summary>
    /// Startmenü direkt an der Leiste, auf der man das Startsymbol anklickt. Beim Dock und bei mittig angeordneten Symbolen steht es
    /// über der Mitte der Leiste, sonst über dem Symbol selbst.
    /// </summary>
    /// <param name="screen">Bildschirmfläche unter der oberen Leiste.</param>
    public static Box MenuAtSymbol(StartMenuSettings menu, TaskbarSettings bar, Box screen)
    {
        var (vertical, dock) = (IsVertical(bar), bar.Kind == BarKind.Dock);
        var at = Taskbar(bar, screen, 0);
        if (bar.Edge == DockEdge.Free || !dock && !bar.FitToContent && bar.Alignment == BarAlignment.Start)
            at = vertical ? at with { Height = bar.Size } : at with { Width = bar.Size };
        var gap = Math.Max(10, bar.Margin);
        // Unter der Maus ragt ein Symbol vergrößert über das Dock hinaus.
        var near = gap + (dock ? Math.Max(0, bar.Size * (0.61 * bar.Dock.Magnify - 0.87)) : 0);
        // Das Menü kommt auf die Seite der Leiste, auf der mehr Platz ist.
        var before = vertical ? at.CenterX > screen.CenterX : at.CenterY > screen.CenterY;
        var room = vertical ? before ? at.X - screen.X : screen.Right - at.Right : before ? at.Y - screen.Y : screen.Bottom - at.Bottom;
        double w = Math.Min(menu.Width, (vertical ? room - near : screen.Width - gap) - gap), h = Math.Min(menu.Height, (vertical ? screen.Height - gap : room - near) - gap);
        var box = vertical
            ? new Box(before ? at.X - near - w : at.Right + near, at.CenterY - h / 2, w, h)
            : new Box(at.CenterX - w / 2, before ? at.Y - near - h : at.Bottom + near, w, h);
        return box.ClampInto(new Box(screen.X + gap, screen.Y + gap, screen.Width - 2 * gap, screen.Height - 2 * gap));
    }
}

/// <summary>Entscheidet, wann eine Leiste hinter ihren Bildschirmrand verschwindet und wann sie wiederkommt.</summary>
public sealed class EdgeHide
{
    /// <summary>So lange bleibt die Leiste noch stehen, nachdem die Maus sie verlassen hat.</summary>
    public const int Linger = 650;
    private long _until, _edge;

    public bool Hidden { get; private set; }

    public void Show(long now) => (Hidden, _until) = (false, now + Linger);

    /// <param name="now">Zeit in Millisekunden.</param>
    /// <param name="inUse">Maus auf der Leiste oder eines ihrer Menüs offen.</param>
    /// <param name="inTheWay">Die Leiste soll Platz machen.</param>
    /// <param name="atEdge">Maus am Bildschirmrand.</param>
    /// <param name="hold">So lange muss die Maus am Rand stehen, bis die Leiste zurückkommt.</param>
    /// <returns>Ob sich <see cref="Hidden"/> geändert hat.</returns>
    public bool Look(long now, bool inUse, bool inTheWay, bool atEdge, int hold = 0)
    {
        if (!atEdge) _edge = 0; else if (_edge == 0) _edge = now;
        if (!Hidden && inUse) _until = now + Linger;
        var hide = inTheWay && (Hidden ? !atEdge || now - _edge < hold : now >= _until);
        if (hide == Hidden) return false;
        if (hide) Hidden = true; else Show(now);
        return true;
    }
}
