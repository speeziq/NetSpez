using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using NetSpez.Models;

namespace NetSpez.Controls;

// An interactive network map: the user and computer in the center, and one card per
// remote address on both sides. Supports hover details, click to select, drag, and zoom.
public sealed class NetworkMap : Control
{
    // Maximum number of distinct remote addresses drawn at once.
    private const int MaxNodes = 16;

    // Zoom limits, so the user cannot zoom into nothing or out past the point of usefulness.
    private const double MinZoom = 0.4;
    private const double MaxZoom = 3.0;

    // Ring positions as a fraction of the base radius.
    private const double OuterRingRatio = 0.86;
    private const double InnerRingRatio = 0.42;

    // Pixels the pointer must move before a press counts as a drag instead of a click.
    private const double DragThreshold = 4;

    // Palette. Colors are stored as Color values so brushes can be created with any opacity.
    private static readonly Color AccentColor = Color.Parse("#2B6CB0");
    private static readonly Color ExternalColor = Color.Parse("#F59E0B");
    private static readonly Color LocalColor = Color.Parse("#22C55E");
    private static readonly Color TextColor = Color.Parse("#E6EDF3");
    private static readonly Color MutedColor = Color.Parse("#8B98A9");
    private static readonly Color PanelColor = Color.Parse("#141C2B");
    private static readonly Color DeviceColor = Color.Parse("#1E2A3D");
    private static readonly Color BgColor = Color.Parse("#0B1019");
    private static readonly Color RingColor = Color.Parse("#1F2A3A");

    // Drives the animation. Ticks about 60 times per second and redraws the map each time.
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(16) };

    // Remote addresses grouped for drawing. Rebuilt every time Update is called.
    private readonly List<NodeGroup> _groups = new();

    // Positions of the nodes as they were drawn in the last frame. Used for hit testing.
    private readonly List<NodeView> _nodes = new();

    // Final drawing scale (user zoom multiplied by the fit-to-window factor).
    private double _scale = 1.0;

    // Number of remote addresses, including those that do not fit on the map.
    private int _addressCount;

    // Total number of connections (not groups), shown in the legend and on the device screen.
    private int _connectionCount;

    // Elapsed animation time in seconds. Every animated value is derived from it.
    private double _time;

    // Current zoom factor (1.0 = 100%).
    private double _zoom = 1.0;

    // Current pan offset in screen pixels, relative to the center of the control.
    private Point _pan;

    // Last known pointer position, used to place the tooltip next to the cursor.
    private Point _pointer;

    // Address of the node under the pointer. Stored as a string, not an object, because
    // Update() creates new group objects and an object reference would go stale.
    private string? _hoverAddress;

    // Drag state.
    private bool _dragging;
    private bool _moved;
    private Point _dragStart;
    private Point _panStart;
    private string? _pressAddress;

    // The connection currently highlighted on the map.
    private ConnectionInfo? _selected;

    // Raised when the user clicks a node (or the background, which sends null).
    public event EventHandler<ConnectionInfo?>? NodeClicked;

    // The connection to highlight. Setting it redraws the map so the matching node glows.
    public ConnectionInfo? Selected
    {
        get => _selected;
        set
        {
            _selected = value;
            InvalidateVisual();
        }
    }

    // Creates the control and subscribes to the animation timer.
    // The timer itself only starts when the control is attached to the window.
    public NetworkMap()
    {
        _timer.Tick += OnTick;
    }

    // Receives the latest connection list from the window.
    // The connections are grouped by remote address, and the groups are sorted so that
    // public addresses come first, then by process name. This keeps related nodes together.
    // Parameters:
    //   items - the connections to show.
    public void Update(IEnumerable<ConnectionInfo> items)
    {
        var list = items.ToList();
        _connectionCount = list.Count;

        _groups.Clear();
        _addressCount = list.Select(c => c.RemoteAddress).Distinct().Count();
        foreach (var grp in list
                     .GroupBy(c => c.RemoteAddress)
                     .OrderBy(g => g.First().IsExternal ? 0 : 1)
                     .ThenBy(g => g.First().ProcessName)
                     .Take(MaxNodes))
        {
            _groups.Add(new NodeGroup(grp.Key, grp.ToList()));
        }

        InvalidateVisual();
    }

    // Called by the timer about 60 times per second.
    // Moves the animation clock forward and asks Avalonia to redraw the control.
    // Parameters:
    //   sender - the timer (not used).
    //   e      - empty event arguments.
    private void OnTick(object? sender, EventArgs e)
    {
        _time += 0.016;
        InvalidateVisual();
    }

    // Runs when the control appears on screen. Starts the animation timer.
    // Parameter:
    //   e - information about the visual tree attachment (not used).
    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _timer.Start();
    }

    // Runs when the control is removed from the screen. Stops the timer so it does not keep
    // running in the background after the window closes.
    // Parameter:
    //   e - information about the visual tree detachment (not used).
    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        _timer.Stop();
    }

    // Main drawing method, called by Avalonia every frame.
    // Drawing order matters: later shapes are painted on top of earlier ones.
    //   1. Background panel.
    //   2. Rings and radar sweep (furthest back).
    //   3. Layout calculation (positions for this frame).
    //   4. Edges, then nodes, then the computer in the center.
    //   5. Legend, hint text, and the tooltip (on top of everything).
    // Parameter:
    //   context - the drawing surface provided by Avalonia.
    public override void Render(DrawingContext context)
    {
        base.Render(context);

        var width = Bounds.Width;
        var height = Bounds.Height;
        if (width <= 0 || height <= 0)
            return;

        context.DrawRectangle(Solid(BgColor), null, new RoundedRect(new Rect(0, 0, width, height), 10, 10));

        // The base radius is the unzoomed size of the map. Zoom is applied later when converting to screen pixels.
        var center = new Point(width / 2 + _pan.X, height / 2 + _pan.Y);

        // Fit the tallest column, but never shrink below 60% (drag to see the rest).
        var rightCount = (_groups.Count + 1) / 2;
        var tallest = Math.Max(
            ColumnHeight(_groups.Take(rightCount)),
            ColumnHeight(_groups.Skip(rightCount)));
        var longest = _groups.Count == 0 ? 0 : _groups.Max(g => Math.Min(g.Items.Count - 1, PerRow));
        var worldWidth = 840.0 + 2 * longest * ChainStep;
        var neededHeight = Math.Max(tallest, 260) + 90;
        var fit = Math.Clamp(Math.Min(width / worldWidth, height / neededHeight), 0.55, 0.85);
        _scale = _zoom * fit;

        BuildLayout(center);
        DrawEdges(context, center);
        DrawNodes(context);
        DrawDevice(context, center);

        if (_groups.Count == 0)
            WriteText(context, "Waiting for connections...", new Point(center.X, center.Y + 130 * _scale), Solid(MutedColor), 13, Align.Center);

        DrawLegend(context);

        var hovered = _nodes.FirstOrDefault(n => n.Group.Address == _hoverAddress)?.Group;
        if (hovered != null)
            DrawTooltip(context, hovered, width, height);
    }

    // Draws the concentric guide circles behind the map. They make distances easy to read.
    // The circles are dashed and faint, so they do not compete with the data.
    // Parameters:
    //   context    - the drawing surface.
    //   center     - the center point of the map in screen pixels.
    //   baseRadius - the unzoomed radius of the map.
    
    // Draws a rotating radar sweep. A bright line leads the sweep and a fading trail of
    // thin lines follows it, which gives the impression of a live scanner.
    // Parameters:
    //   context    - the drawing surface.
    //   center     - the center point of the map.
    //   baseRadius - the unzoomed radius, used to set the sweep length.
    
    // Calculates where every node is on screen for the current frame.
    // Public nodes go on the outer ring and local nodes on the inner ring. Each ring
    // rotates slowly in opposite directions, so the map looks alive.
    // Results are stored in _nodes, which Render, hit testing, and the edges all use.
    // Parameters:
    //   center     - the center point of the map.
    //   baseRadius - the unzoomed radius of the map.
        // Number of icons in one row of a chain, and the spacing between icons and rows.
    private const int PerRow = 6;
    private const int ChainStep = 90;
    private const int RowStep = 66;

    // Returns the height of a card including the layers behind it.
    // Parameter:
    //   group - the card's connections.
    private static double CardHeight(NodeGroup group) =>
        RowStep * Math.Max(1, (group.Items.Count - 1 + PerRow - 1) / PerRow);

    // Returns the total height of a column of cards, with a 10px gap after each.
    // Parameter:
    //   column - the cards of one column.
    private static double ColumnHeight(IEnumerable<NodeGroup> column) =>
        column.Sum(g => CardHeight(g) + 10);

    // Places the cards in two columns, leaving room for each card's layers.
    // Parameter:
    //   center - the center point of the map in screen pixels.
    private void BuildLayout(Point center)
    {
        _nodes.Clear();
        var rightCount = (_groups.Count + 1) / 2;

        foreach (var onRight in new[] { true, false })
        {
            var column = (onRight ? _groups.Take(rightCount) : _groups.Skip(rightCount)).ToList();
            var x = center.X + (onRight ? 290 : -290) * _scale;
            var top = center.Y - ColumnHeight(column) / 2 * _scale;

            foreach (var group in column)
            {
                _nodes.Add(new NodeView(group, new Point(x, top + 27 * _scale), 26 * _scale, onRight ? 0 : Math.PI));
                top += (CardHeight(group) + 10) * _scale;
            }
        }
    }

    // Places a list of groups evenly on one ring and adds them to _nodes.
    // The first node starts at the top of the circle (-PI/2) and the rest follow clockwise.
    // The node size grows with the number of connections, up to a limit.
    // Parameters:
    //   ring       - the groups to place on this ring.
    //   center     - the center point of the map.
    //   ringRadius - the unzoomed radius of this ring.
    //   spin       - extra rotation in radians, which makes the ring turn over time.
    
    // Draws a curved line from the computer to every node, plus small dots moving along it.
    // Lines are colored by connection state. The hovered or selected node gets a thicker,
    // brighter line, a solid stroke, and more flowing dots.
    // Parameters:
    //   context - the drawing surface.
    //   center  - the center point of the map (where the lines start).
        // Draws a glowing curve from the computer to every card, with data packets moving on it.
    // The color shows the connection state, and the thickness shows how many connections there are.
    // Parameters:
    //   context - the drawing surface.
    //   center  - the position of the computer.
    private void DrawEdges(DrawingContext context, Point center)
    {
        var focused = _hoverAddress != null || _nodes.Any(n => IsSelected(n.Group));

        for (var i = 0; i < _nodes.Count; i++)
        {
            var node = _nodes[i];
            var group = node.Group;
            var side = node.Angle == 0 ? 1 : -1;
            var start = new Point(center.X + side * 82 * _scale, center.Y);
            var end = new Point(node.Center.X - side * 115 * _scale, node.Center.Y);
            var control = new Point((start.X + end.X) / 2, end.Y);
            var color = StateColor(group.Items[0].State);

            var isHot = group.Address == _hoverAddress || IsSelected(group);
            var opacity = isHot ? 1.0 : focused ? 0.15 : 0.65;
            var thickness = 1.5 + Math.Min(group.Items.Count, 6) * 0.5;

            var geometry = new StreamGeometry();
            using (var sg = geometry.Open())
            {
                sg.BeginFigure(start, false);
                sg.QuadraticBezierTo(control, end);
                sg.EndFigure(false);
            }
            context.DrawGeometry(null, new Pen(Solid(color, opacity * 0.2), thickness + 6), geometry);
            context.DrawGeometry(null, new Pen(Solid(color, opacity), thickness), geometry);

            for (var k = 0; k < 2; k++)
            {
                var t = Frac(_time * 0.4 + i * 0.137 + k * 0.5);
                context.DrawEllipse(Solid(TextColor, opacity), null, QuadraticPoint(start, control, end, t), 2.6, 2.6);
            }
        }
    }

    // Draws every node: a soft glow, a solid core, and labels on the outer side.
    // External nodes pulse slightly so they stand out. Labels appear at a zoom level
    // that leaves room for them, or always for the hovered or selected node.
    // Parameter:
    //   context - the drawing surface.
        // Draws every remote address as a card: a server icon for Internet addresses or a
    // router icon for local devices, then the application, the address, and the location.
    // Parameter:
    //   context - the drawing surface.
    private void DrawNodes(DrawingContext context)
    {
        const string server = "M4,2 H20 V8 H4 Z M4,9 H20 V15 H4 Z M4,16 H20 V22 H4 Z";
        const string router = "M2,13 H22 V21 H2 Z M16,4 H18 V13 H16 Z M6,7 H8 V13 H6 Z";

        foreach (var node in _nodes)
        {
            var group = node.Group;
            var first = group.Items[0];
            var color = group.IsExternal ? ExternalColor : LocalColor;
            var active = group.Address == _hoverAddress || IsSelected(group);

            // Everything inside this block uses card coordinates, with (0,0) at the card center.
            var matrix = Matrix.CreateScale(_scale, _scale) * Matrix.CreateTranslation(node.Center.X, node.Center.Y);
            using (context.PushTransform(matrix))
            {
                // Chain: every extra connection gets its own icon behind the card.
                // Long chains wrap into rows of PerRow, joined by a vertical bar.
                var side = node.Angle == 0 ? 1 : -1;
                var extra = group.Items.Count - 1;
                var rows = (extra + PerRow - 1) / PerRow;
                var bar = new Pen(Solid(color, 0.35), 8);
                var line = new Pen(Solid(color), 2);

                if (rows > 1)
                {
                    var topPoint = new Point(side * 122, -8);
                    var bottomPoint = new Point(side * 122, -8 + (rows - 1) * RowStep);
                    context.DrawLine(bar, topPoint, bottomPoint);
                    context.DrawLine(line, topPoint, bottomPoint);
                }

                for (var row = 0; row < rows; row++)
                {
                    var inRow = Math.Min(PerRow, extra - row * PerRow);
                    var y = -8 + row * RowStep;
                    var start = new Point(side * (row == 0 ? 115 : 122), y);
                    var end = new Point(side * (115 + inRow * ChainStep - ChainStep / 2), y);
                    context.DrawLine(bar, start, end);
                    context.DrawLine(line, start, end);

                    // A data packet moving along the bar.
                    var packet = start.X + (end.X - start.X) * Frac(_time * 0.5 + row * 0.2);
                    context.DrawEllipse(Solid(TextColor), null, new Point(packet, y), 3, 3);
                }

                for (var i = 1; i < group.Items.Count; i++)
                {
                    var item = group.Items[i];
                    var row = (i - 1) / PerRow;
                    var column = (i - 1) % PerRow;
                    var x = side * (115 + column * ChainStep + ChainStep / 2);
                    var y = -8 + row * RowStep;

                    context.DrawEllipse(Solid(PanelColor), new Pen(Solid(color), 1.8), new Point(x, y), 17, 17);
                    DrawIcon(context, group.IsExternal ? server : router, new Point(x - 12, y - 12), color);

                    using (context.PushClip(new Rect(x - 44, y + 18, 88, 28)))
                    {
                        WriteText(context, item.ProcessName, new Point(x, y + 18), Solid(TextColor), 10, Align.Center);
                        WriteText(context, $":{item.RemotePort}  PID {item.ProcessId}", new Point(x, y + 31), Solid(MutedColor), 9, Align.Center);
                    }
                }

                context.DrawRectangle(
                    Solid(PanelColor),
                    new Pen(Solid(color, active ? 1 : 0.45), active ? 2.5 : 1),
                    new RoundedRect(new Rect(-115, -27, 230, 54), 12, 12));
                context.DrawEllipse(Solid(color, 0.18), null, new Point(-90, 0), 18, 18);
                DrawIcon(context, group.IsExternal ? server : router, new Point(-102, -12), color);

                var name = group.Items.Count > 1 ? $"{first.ProcessName}  ×{group.Items.Count}" : first.ProcessName;
                var place = group.IsExternal ? first.Location : "Local device";

                // The clip keeps long names inside the card.
                using (context.PushClip(new Rect(-66, -27, 176, 54)))
                {
                    WriteText(context, name, new Point(-64, -23), Solid(TextColor), 13, Align.Left);
                    WriteText(context, group.Address, new Point(-64, -6), Solid(color), 11, Align.Left);
                    WriteText(context, place, new Point(-64, 9), Solid(MutedColor), 10, Align.Left);
                }
            }
        }
    }

    // Draws a vector icon designed on a 24x24 grid.
    // Parameters:
    //   context - the drawing surface.
    //   path    - the icon shape as path data.
    //   at      - top-left corner of the icon.
    //   color   - fill color.
    private static void DrawIcon(DrawingContext context, string path, Point at, Color color)
    {
        using (context.PushTransform(Matrix.CreateTranslation(at.X, at.Y)))
            context.DrawGeometry(Solid(color), null, StreamGeometry.Parse(path));
    }

    // Draws a monitor in the center that represents this computer.
    // The glow breathes, a scan line moves down the screen, and the active connection count
    // is shown on the screen when the zoom is large enough to read it.
    // Parameters:
    //   context - the drawing surface.
    //   center  - the center point of the map.
    private void DrawDevice(DrawingContext context, Point center)
    {
        var s = _scale;

        // The user sitting at this computer: head, shoulders, and account name.
        context.DrawEllipse(Solid(AccentColor), null, new Point(center.X, center.Y - 112 * s), 15 * s, 15 * s);
        context.DrawRectangle(Solid(AccentColor), null,
            new RoundedRect(new Rect(center.X - 26 * s, center.Y - 94 * s, 52 * s, 28 * s), 14 * s, 14 * s));
        WriteText(context, Environment.UserName, new Point(center.X, center.Y - 148 * s), Solid(TextColor), 13, Align.Center);

        // Breathing glow behind the monitor.
        var pulse = 1 + 0.05 * Math.Sin(_time * 2.2);
        var glow = 95 * s * pulse;
        context.DrawEllipse(Solid(AccentColor, 0.14), null, center, glow, glow);

        // Monitor body.
        var body = new Rect(center.X - 80 * s, center.Y - 55 * s, 160 * s, 100 * s);
        context.DrawRectangle(Solid(DeviceColor), new Pen(Solid(AccentColor), 2 * s), new RoundedRect(body, 8 * s, 8 * s));

        // Screen.
        var screen = new Rect(center.X - 70 * s, center.Y - 45 * s, 140 * s, 80 * s);
        context.DrawRectangle(Solid(AccentColor, 0.9), null, new RoundedRect(screen, 4 * s, 4 * s));

        // Scan line that moves from the top to the bottom of the screen, then starts again.
        var scanY = screen.Top + screen.Height * Frac(_time * 0.6);
        context.DrawLine(
            new Pen(Solid(TextColor, 0.35), 1.5 * s),
            new Point(screen.Left, scanY),
            new Point(screen.Right, scanY));

        // Stand neck and base.
        var stand = new Rect(center.X - 12 * s, center.Y + 45 * s, 24 * s, 14 * s);
        context.DrawRectangle(Solid(DeviceColor), null, new RoundedRect(stand, 3 * s, 3 * s));

        var baseRect = new Rect(center.X - 50 * s, center.Y + 58 * s, 100 * s, 6 * s);
        context.DrawRectangle(Solid(DeviceColor), null, new RoundedRect(baseRect, 3 * s, 3 * s));

        // Active connection count, shown only when there is enough room to read it.
        if (s >= 0.8)
        {
            WriteText(context, $"{_connectionCount} active", new Point(center.X, center.Y - 12 * s), Solid(TextColor), 13, Align.Center);
        }

        // Machine name under the stand.
        WriteText(context, Environment.MachineName, new Point(center.X, center.Y + 72 * s), Solid(TextColor), 13, Align.Center);
    }

    // Draws the legend box in the top-left corner. It shows how many public and local
    // addresses are on the map, the total number of connections, and the current zoom.
    // Parameter:
    //   context - the drawing surface.
        // Notes in the corner when some addresses do not fit on the map.
    // Parameter:
    //   context - the drawing surface.
    private void DrawLegend(DrawingContext context)
    {
        var hidden = _addressCount - _groups.Count;
        if (hidden > 0)
            WriteText(context, $"+{hidden} more in the table", new Point(14, 10), Solid(MutedColor), 11, Align.Left);
    }

    // Draws one row of the legend: a colored dot followed by a label.
    // Parameters:
    //   context - the drawing surface.
    //   origin  - top-left point of the row.
    //   color   - color of the dot.
    //   text    - the label text.
    
    // Draws a tooltip next to the pointer with the full details of a hovered node.
    // The tooltip shows the process names, the address, location, owner, and up to five
    // connections. It is moved to the other side of the pointer, or pushed inside the
    // control, when it would otherwise go off the edge.
    // Parameters:
    //   context - the drawing surface.
    //   group   - the node being hovered.
    //   width   - width of the control.
    //   height  - height of the control.
    private void DrawTooltip(DrawingContext context, NodeGroup group, double width, double height)
    {
        var first = group.Items[0];
        var processes = string.Join(", ", group.Items.Select(i => i.ProcessName).Distinct());
        var owner = string.IsNullOrEmpty(first.Organization) ? "Unknown" : first.Organization;

        var lines = new List<(string Text, Color Color, double Size)>
        {
            (processes, TextColor, 13),
            ($"Address: {group.Address}", MutedColor, 11),
            ($"Location: {first.Location}", MutedColor, 11),
            ($"Owner: {owner}", MutedColor, 11),
            ($"Connections: {group.Items.Count}", MutedColor, 11)
        };

        foreach (var item in group.Items.Take(5))
        {
            lines.Add(($"{item.Protocol}  port {item.RemotePort}  {item.State}  PID {item.ProcessId}", MutedColor, 11));
        }

        if (group.Items.Count > 5)
            lines.Add(($"+ {group.Items.Count - 5} more", MutedColor, 11));

        const double boxWidth = 300;
        var boxHeight = 16 + lines.Count * 17;

        // Place the tooltip to the lower-right of the pointer by default.
        var x = _pointer.X + 16;
        var y = _pointer.Y + 16;

        // Flip to the left or move up when it would leave the control.
        if (x + boxWidth > width - 8)
            x = _pointer.X - boxWidth - 16;
        if (y + boxHeight > height - 8)
            y = height - boxHeight - 8;

        x = Math.Max(8, x);
        y = Math.Max(8, y);

        var rect = new Rect(x, y, boxWidth, boxHeight);
        context.DrawRectangle(Solid(PanelColor, 0.96), new Pen(Solid(AccentColor), 1), new RoundedRect(rect, 8, 8));

        var ty = y + 10;
        foreach (var line in lines)
        {
            WriteText(context, line.Text, new Point(x + 12, ty), Solid(line.Color), line.Size, Align.Left);
            ty += 17;
        }
    }

    // Converts a pointer position into a hit on a node.
    // Checks the nodes from top to bottom (last drawn is on top), with a small margin
    // around each circle so nodes are easy to hit.
    // Parameter:
    //   point - the pointer position in control coordinates.
    // Returns the group under the pointer, or null when nothing is there.
        // Finds the card under the pointer.
    // Parameter:
    //   point - the pointer position in control coordinates.
    // Returns the group of that card, or null when nothing is there.
    private NodeGroup? HitTest(Point point) =>
        _nodes.FirstOrDefault(n =>
        {
            var chain = Math.Min(n.Group.Items.Count - 1, PerRow) * ChainStep;
            var left = 115 + (n.Angle == 0 ? 0 : chain);
            return new Rect(n.Center.X - left * _scale, n.Center.Y - 27 * _scale, (230 + chain) * _scale, CardHeight(n.Group) * _scale)
                .Contains(point);
        })?.Group;

    // Runs when the mouse moves over the control.
    // While dragging, it moves the map with the pointer. Otherwise it updates the hovered node,
    // the cursor shape, and the tooltip position.
    // Parameter:
    //   e - pointer event data (position, buttons).
    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        _pointer = e.GetPosition(this);

        if (_dragging)
        {
            _pan = new Point(
                _panStart.X + (_pointer.X - _dragStart.X),
                _panStart.Y + (_pointer.Y - _dragStart.Y));

            if (Distance(_pointer, _dragStart) > DragThreshold)
                _moved = true;

            InvalidateVisual();
            return;
        }

        var address = HitTest(_pointer)?.Address;
        if (address != _hoverAddress)
        {
            _hoverAddress = address;
            Cursor = new Cursor(address != null ? StandardCursorType.Hand : StandardCursorType.Arrow);
        }

        InvalidateVisual();
    }

    // Runs when the left mouse button goes down.
    // A double-click resets the view. A single press starts a possible drag and captures
    // the pointer, so dragging keeps working even when the mouse leaves the control.
    // Parameter:
    //   e - pointer event data (buttons, click count).
    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);

        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
            return;

        var pos = e.GetPosition(this);

        if (e.ClickCount == 2)
        {
            _pan = new Point(0, 0);
            _zoom = 1.0;
            InvalidateVisual();
            e.Handled = true;
            return;
        }

        _dragging = true;
        _moved = false;
        _dragStart = pos;
        _panStart = _pan;
        _pressAddress = HitTest(pos)?.Address;

        e.Pointer.Capture(this);
        e.Handled = true;
    }

    // Runs when the left mouse button is released.
    // If the pointer barely moved, the press counts as a click. A click on a node selects
    // its connection; a click on empty space clears the selection.
    // Parameter:
    //   e - pointer event data (not used beyond releasing capture).
    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);

        if (!_dragging)
            return;

        _dragging = false;
        e.Pointer.Capture(null);

        // A drag is not a click, so do nothing when the pointer moved.
        if (_moved)
            return;

        var group = _pressAddress == null
            ? null
            : _groups.FirstOrDefault(g => g.Address == _pressAddress);

        Selected = group?.Items[0];
        NodeClicked?.Invoke(this, Selected);
    }

    // Runs when the mouse wheel turns. Zooms in or out around the cursor, so the point
    // under the mouse stays under the mouse. Without this adjustment the map would
    // jump toward the center while zooming.
    // Parameter:
    //   e - wheel event data. Delta.Y is positive when scrolling up (zoom in).
    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        base.OnPointerWheelChanged(e);

        var factor = e.Delta.Y > 0 ? 1.12 : 1 / 1.12;
        var newZoom = Math.Clamp(_zoom * factor, MinZoom, MaxZoom);

        var cursor = e.GetPosition(this);
        var cx = Bounds.Width / 2;
        var cy = Bounds.Height / 2;

        // Convert the cursor position to map coordinates at the old zoom,
        // then choose a new pan so that same map point stays under the cursor.
        var wx = (cursor.X - cx - _pan.X) / _zoom;
        var wy = (cursor.Y - cy - _pan.Y) / _zoom;

        _pan = new Point(
            cursor.X - cx - wx * newZoom,
            cursor.Y - cy - wy * newZoom);
        _zoom = newZoom;

        InvalidateVisual();
        e.Handled = true;
    }

    // Runs when the pointer leaves the control. Clears the hover state so no tooltip stays on screen.
    // Parameter:
    //   e - pointer event data (not used).
    protected override void OnPointerExited(PointerEventArgs e)
    {
        base.OnPointerExited(e);
        _hoverAddress = null;
        Cursor = new Cursor(StandardCursorType.Arrow);
        InvalidateVisual();
    }

    // Checks whether a group contains the currently selected connection.
    // Parameter:
    //   group - the group to check.
    // Returns true when the selected connection belongs to this group.
    private bool IsSelected(NodeGroup group) =>
        _selected != null && group.Items.Contains(_selected);

    // Chooses the line color from a connection state, so the state is readable at a glance.
    // Established connections are green, waiting or closing states are gray, connection
    // attempts are amber, and UDP (stateless) traffic is light blue.
    // Parameter:
    //   state - the state text from netstat or ss.
    // Returns the color for the state.
    private static Color StateColor(string state) => state switch
    {
        "ESTABLISHED" or "ESTAB" => Color.Parse("#22C55E"),
        "SYN_SENT" or "SYN_RECEIVED" or "SYN-SENT" or "SYN-RECV" => Color.Parse("#F59E0B"),
        "TIME_WAIT" or "CLOSE_WAIT" or "FIN_WAIT_1" or "FIN_WAIT_2"
            or "TIME-WAIT" or "CLOSE-WAIT" or "FIN-WAIT-1" or "FIN-WAIT-2"
            or "CLOSING" or "LAST_ACK" or "LAST-ACK" => Color.Parse("#94A3B8"),
        "STATELESS" or "UNCONN" => Color.Parse("#38BDF8"),
        _ => Color.Parse("#A78BFA")
    };

    // Calculates the bend point of the curved line from the center to a node.
    // The bend is perpendicular to the straight line, and it alternates side by index,
    // so neighboring lines curve in opposite directions and do not overlap.
    // Parameters:
    //   center - the start of the line (computer in the center).
    //   end    - the node position.
    //   index  - the node index, used to alternate the bend direction.
    // Returns the control point for the quadratic curve.
    private static Point ControlPoint(Point center, Point end, int index)
    {
        var dx = end.X - center.X;
        var dy = end.Y - center.Y;
        var length = Math.Sqrt(dx * dx + dy * dy);
        if (length < 1)
            return center;

        var sign = index % 2 == 0 ? 1 : -1;
        var mid = new Point((center.X + end.X) / 2, (center.Y + end.Y) / 2);
        var bend = length * 0.14 * sign;

        return new Point(mid.X - dy / length * bend, mid.Y + dx / length * bend);
    }

    // Returns the point at position t (0 to 1) along a quadratic Bezier curve.
    // This is used to move the flow dots along the curved edges.
    // Parameters:
    //   p0      - start point.
    //   control - control point that bends the curve.
    //   p2      - end point.
    //   t       - position along the curve, from 0 (start) to 1 (end).
    // Returns the point on the curve.
    private static Point QuadraticPoint(Point p0, Point control, Point p2, double t)
    {
        var u = 1 - t;
        var x = u * u * p0.X + 2 * u * t * control.X + t * t * p2.X;
        var y = u * u * p0.Y + 2 * u * t * control.Y + t * t * p2.Y;
        return new Point(x, y);
    }

    // Returns the fractional part of a number (for example 2.75 gives 0.75).
    // Used to make values repeat smoothly over time, such as the moving scan line.
    // Parameter:
    //   value - the number to process.
    // Returns a value from 0 (inclusive) to 1 (exclusive).
    private static double Frac(double value) => value - Math.Floor(value);

    // Returns the straight-line distance between two points.
    // Parameters:
    //   a - first point.
    //   b - second point.
    // Returns the distance in pixels.
    private static double Distance(Point a, Point b)
    {
        var dx = a.X - b.X;
        var dy = a.Y - b.Y;
        return Math.Sqrt(dx * dx + dy * dy);
    }

    // Creates a solid brush with the given color and opacity.
    // Parameters:
    //   color   - the color.
    //   opacity - 0 (transparent) to 1 (solid).
    // Returns the brush.
    private static IBrush Solid(Color color, double opacity = 1.0) =>
        new SolidColorBrush(color, opacity);

    // Draws a line of text at a given point, with alignment.
    // Avalonia does not align text automatically on a DrawingContext, so the
    // measured width of the text is subtracted when right or center alignment is needed.
    // Parameters:
    //   context - the drawing surface.
    //   text    - the text to write.
    //   origin  - the reference point for the text.
    //   brush   - the text brush.
    //   size    - font size in pixels.
    //   align   - Left, Right, or Center relative to origin.
    private static void WriteText(DrawingContext context, string text, Point origin, IBrush brush, double size, Align align)
    {
        var formatted = new FormattedText(
            text,
            CultureInfo.CurrentCulture,
            FlowDirection.LeftToRight,
            Typeface.Default,
            size,
            brush);

        var x = align switch
        {
            Align.Right => origin.X - formatted.Width,
            Align.Center => origin.X - formatted.Width / 2,
            _ => origin.X
        };

        context.DrawText(formatted, new Point(x, origin.Y));
    }

    // Horizontal alignment options for WriteText.
    private enum Align { Left, Right, Center }

    // One remote address and all the connections that go to it.
    // Several connections to the same address (for example, several browser tabs
    // talking to the same server) are shown as a single node.
    private sealed record NodeGroup(string Address, IReadOnlyList<ConnectionInfo> Items)
    {
        // True when the address is on the public Internet. Taken from the first connection,
        // because every connection in the group shares the same remote address.
        public bool IsExternal => Items[0].IsExternal;
    }

    // A node placed on the screen for the current frame.
    // Center and Radius are in screen pixels, Angle is the direction from the map center.
    private sealed record NodeView(NodeGroup Group, Point Center, double Radius, double Angle);
}

// ============================================================
// MIT License | NetSpez
// Development: Speeziq & neyvex
// ============================================================
