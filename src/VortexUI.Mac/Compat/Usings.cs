// Unter diesen Namen spricht der gemeinsame Quelltext die Oberfläche an. Hier steht, was unter macOS dahinter steckt.
global using Avalonia;
global using Avalonia.Controls;
global using Avalonia.Interactivity;
global using Avalonia.Layout;
global using Avalonia.Media;
global using System.IO;
global using System.Windows;
global using System.Windows.Controls;
global using System.Windows.Input;
global using System.Windows.Media;
global using System.Windows.Threading;
global using VortexUI.Core;
global using VortexUI.Platform;

global using UIElement = Avalonia.Controls.Control;
global using FrameworkElement = Avalonia.Controls.Control;
global using DependencyObject = Avalonia.AvaloniaObject;
global using DependencyProperty = Avalonia.AvaloniaProperty;
global using Visual = Avalonia.Visual;
global using Application = System.Windows.Application;
global using Dispatcher = Avalonia.Threading.Dispatcher;
global using DispatcherPriority = Avalonia.Threading.DispatcherPriority;
global using DispatcherTimer = System.Windows.Threading.DispatcherTimer;

global using Border = System.Windows.Controls.Border;
global using Button = System.Windows.Controls.Button;
global using CheckBox = System.Windows.Controls.CheckBox;
global using ContextMenu = System.Windows.Controls.ContextMenu;
global using Grid = System.Windows.Controls.Grid;
global using MenuItem = System.Windows.Controls.MenuItem;
global using Orientation = Avalonia.Layout.Orientation;
global using Panel = Avalonia.Controls.Panel;
global using RadioButton = System.Windows.Controls.RadioButton;
global using StackPanel = System.Windows.Controls.StackPanel;
global using TextBox = System.Windows.Controls.TextBox;
global using ToggleButton = Avalonia.Controls.Primitives.ToggleButton;
global using UniformGrid = Avalonia.Controls.Primitives.UniformGrid;
global using Window = System.Windows.Window;
global using Popup = System.Windows.Controls.Primitives.Popup;
global using PlacementMode = System.Windows.Controls.Primitives.PlacementMode;
global using IDataObject = System.Windows.IDataObject;
global using DataObject = System.Windows.DataObject;
global using DataFormats = System.Windows.DataFormats;
global using DragDrop = System.Windows.DragDrop;
global using DragDropEffects = Avalonia.Input.DragDropEffects;
global using WindowState = Avalonia.Controls.WindowState;

global using Brush = Avalonia.Media.IBrush;
global using DrawingContext = System.Windows.Media.DrawingContext;
global using DropShadowEffect = Avalonia.Media.DropShadowDirectionEffect;
global using Geometry = Avalonia.Media.Geometry;
global using ImageSource = Avalonia.Media.IImage;
global using Pen = Avalonia.Media.Pen;
global using RenderOptions = System.Windows.Media.RenderOptions;
global using StreamGeometry = System.Windows.Media.StreamGeometry;
global using Transform = Avalonia.Media.Transform;

global using Ellipse = Avalonia.Controls.Shapes.Ellipse;
global using Line = Avalonia.Controls.Shapes.Line;
global using Polyline = Avalonia.Controls.Shapes.Polyline;
global using Rectangle = Avalonia.Controls.Shapes.Rectangle;
global using Shape = Avalonia.Controls.Shapes.Shape;

global using OpenFileDialog = Microsoft.Win32.OpenFileDialog;
global using OpenFolderDialog = Microsoft.Win32.OpenFolderDialog;
global using SaveFileDialog = Microsoft.Win32.SaveFileDialog;
global using ResourceDictionary = Avalonia.Controls.IResourceDictionary;
global using Style = Avalonia.Styling.Style;
global using static System.Windows.Names;

global using Key = Avalonia.Input.Key;
global using KeyEventArgs = Avalonia.Input.KeyEventArgs;
global using ScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility;
