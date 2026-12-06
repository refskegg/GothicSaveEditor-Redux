using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using GSE.Core.Bridge;
using GSE.Daedalus.Graph;
using GSE.Daedalus.Layout;
using GSE.Desktop.Services;
using MaterialDesignThemes.Wpf;

namespace GSE.Desktop.Controls
{
    public sealed class DaedalusGraphCanvas : Border
    {
        private readonly Canvas _canvas;
        private readonly MatrixTransform _transform = new();
        private readonly IDaedalusLiveStateEvaluator _liveEvaluator = new DaedalusLiveStateEvaluator();
        private Point? _panStart;
        private Matrix _panStartMatrix;
        private readonly Dictionary<string, Border> _nodeBorders = new(StringComparer.OrdinalIgnoreCase);

        public static readonly DependencyProperty FullGraphProperty =
            DependencyProperty.Register(
                nameof(FullGraph),
                typeof(DaedalusGraph),
                typeof(DaedalusGraphCanvas),
                new PropertyMetadata(null, OnGraphPropertyChanged));

        public static readonly DependencyProperty LayoutResultProperty =
            DependencyProperty.Register(
                nameof(LayoutResult),
                typeof(GraphLayoutResult),
                typeof(DaedalusGraphCanvas),
                new PropertyMetadata(null, OnGraphPropertyChanged));

        public static readonly DependencyProperty SelectedNodeIdProperty =
            DependencyProperty.Register(
                nameof(SelectedNodeId),
                typeof(string),
                typeof(DaedalusGraphCanvas),
                new PropertyMetadata(null, OnGraphPropertyChanged));

        public static readonly DependencyProperty LiveOverlayEnabledProperty =
            DependencyProperty.Register(
                nameof(LiveOverlayEnabled),
                typeof(bool),
                typeof(DaedalusGraphCanvas),
                new PropertyMetadata(true, OnGraphPropertyChanged));

        public static readonly DependencyProperty SaveStateProviderProperty =
            DependencyProperty.Register(
                nameof(SaveStateProvider),
                typeof(ISaveVariableStateProvider),
                typeof(DaedalusGraphCanvas),
                new PropertyMetadata(null, OnGraphPropertyChanged));

        public static readonly DependencyProperty LiveStateVersionProperty =
            DependencyProperty.Register(
                nameof(LiveStateVersion),
                typeof(int),
                typeof(DaedalusGraphCanvas),
                new PropertyMetadata(0, OnGraphPropertyChanged));

        public DaedalusGraph? FullGraph
        {
            get => (DaedalusGraph?)GetValue(FullGraphProperty);
            set => SetValue(FullGraphProperty, value);
        }

        public GraphLayoutResult? LayoutResult
        {
            get => (GraphLayoutResult?)GetValue(LayoutResultProperty);
            set => SetValue(LayoutResultProperty, value);
        }

        public string? SelectedNodeId
        {
            get => (string?)GetValue(SelectedNodeIdProperty);
            set => SetValue(SelectedNodeIdProperty, value);
        }

        public bool LiveOverlayEnabled
        {
            get => (bool)GetValue(LiveOverlayEnabledProperty);
            set => SetValue(LiveOverlayEnabledProperty, value);
        }

        public ISaveVariableStateProvider? SaveStateProvider
        {
            get => (ISaveVariableStateProvider?)GetValue(SaveStateProviderProperty);
            set => SetValue(SaveStateProviderProperty, value);
        }

        public int LiveStateVersion
        {
            get => (int)GetValue(LiveStateVersionProperty);
            set => SetValue(LiveStateVersionProperty, value);
        }

        public event Action<DaedalusGraphNode>? NodeSelected;
        public event Action<DaedalusGraphNode>? NodeDoubleClicked;
        public event Action<DaedalusGraphNode>? NodeBacktrackRequested;
        public event Action<DaedalusGraphNode>? NodeCodePreviewRequested;
        public event Action<DaedalusGraphNode>? NodeOpenInSaveEditorRequested;

        public DaedalusGraphCanvas()
        {
            ClipToBounds = true;
            Background = Brushes.Transparent;

            _canvas = new Canvas
            {
                RenderTransform = _transform,
                Background = Brushes.Transparent
            };
            Child = _canvas;

            MouseWheel += OnMouseWheelZoom;
            MouseLeftButtonDown += OnBackgroundMouseDown;
            MouseMove += OnBackgroundMouseMove;
            MouseLeftButtonUp += OnBackgroundMouseUp;
        }

        private static void OnGraphPropertyChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        {
            if (d is DaedalusGraphCanvas control)
                control.RenderGraph();
        }

        public void ZoomIn() => ZoomAtCenter(1.2);
        public void ZoomOut() => ZoomAtCenter(1.0 / 1.2);

        public void ResetZoom()
        {
            _transform.Matrix = Matrix.Identity;
        }

        public void FitToView()
        {
            var layout = LayoutResult;
            if (layout == null || layout.Nodes.Count == 0 || ActualWidth <= 10 || ActualHeight <= 10)
            {
                ResetZoom();
                return;
            }

            double scaleX = ActualWidth / Math.Max(1, layout.CanvasWidth);
            double scaleY = ActualHeight / Math.Max(1, layout.CanvasHeight);
            double scale = Math.Clamp(Math.Min(scaleX, scaleY) * 0.92, 0.25, 1.5);

            double offsetX = (ActualWidth - layout.CanvasWidth * scale) / 2.0;
            double offsetY = (ActualHeight - layout.CanvasHeight * scale) / 2.0;

            var m = Matrix.Identity;
            m.Scale(scale, scale);
            m.Translate(offsetX, offsetY);
            _transform.Matrix = m;
        }

        public void CenterAndZoomOnNode(string nodeId, double targetScale = 1.05)
        {
            var layout = LayoutResult;
            if (layout == null || ActualWidth <= 10 || ActualHeight <= 10 || string.IsNullOrWhiteSpace(nodeId))
            {
                FitToView();
                return;
            }

            PositionedNode? pNode = layout.Nodes.FirstOrDefault(n =>
                n.Node.Id.Equals(nodeId, StringComparison.OrdinalIgnoreCase));
            if (pNode == null)
            {
                FitToView();
                return;
            }

            double cx = pNode.X + pNode.Width / 2.0;
            double cy = pNode.Y + pNode.Height / 2.0;
            double scale = Math.Clamp(targetScale, 0.75, 1.4);

            var m = Matrix.Identity;
            m.Scale(scale, scale);
            m.Translate(ActualWidth / 2.0 - cx * scale, ActualHeight / 2.0 - cy * scale);
            _transform.Matrix = m;

            if (_nodeBorders.TryGetValue(pNode.Node.Id, out Border? border))
            {
                var anim = new DoubleAnimation
                {
                    From = 0.45,
                    To = 1.0,
                    Duration = new Duration(TimeSpan.FromSeconds(0.25)),
                    RepeatBehavior = new RepeatBehavior(2),
                    AutoReverse = true
                };
                border.BeginAnimation(OpacityProperty, anim);
            }
        }

        private void ZoomAtCenter(double factor)
        {
            var center = new Point(ActualWidth / 2.0, ActualHeight / 2.0);
            ApplyZoom(factor, center);
        }

        private void OnMouseWheelZoom(object sender, MouseWheelEventArgs e)
        {
            double factor = e.Delta > 0 ? 1.15 : (1.0 / 1.15);
            ApplyZoom(factor, e.GetPosition(this));
            e.Handled = true;
        }

        private void ApplyZoom(double factor, Point pivot)
        {
            var m = _transform.Matrix;
            double currentScale = m.M11;
            double targetScale = Math.Clamp(currentScale * factor, 0.25, 2.5);
            double actualFactor = targetScale / Math.Max(0.0001, currentScale);

            m.ScaleAt(actualFactor, actualFactor, pivot.X, pivot.Y);
            _transform.Matrix = m;
        }

        private void OnBackgroundMouseDown(object sender, MouseButtonEventArgs e)
        {
            if (e.Source == this || e.Source == _canvas)
            {
                _panStart = e.GetPosition(this);
                _panStartMatrix = _transform.Matrix;
                CaptureMouse();
            }
        }

        private void OnBackgroundMouseMove(object sender, MouseEventArgs e)
        {
            if (_panStart.HasValue && e.LeftButton == MouseButtonState.Pressed)
            {
                var pos = e.GetPosition(this);
                var delta = pos - _panStart.Value;
                var m = _panStartMatrix;
                m.Translate(delta.X, delta.Y);
                _transform.Matrix = m;
            }
        }

        private void OnBackgroundMouseUp(object sender, MouseButtonEventArgs e)
        {
            if (_panStart.HasValue)
            {
                _panStart = null;
                ReleaseMouseCapture();
            }
        }

        public void RenderGraph()
        {
            _canvas.Children.Clear();
            _nodeBorders.Clear();

            var layout = LayoutResult;
            if (layout == null || layout.Nodes.Count == 0)
                return;

            _canvas.Width = layout.CanvasWidth;
            _canvas.Height = layout.CanvasHeight;

            var posMap = layout.Nodes.ToDictionary(n => n.Node.Id, StringComparer.OrdinalIgnoreCase);
            var primaryBrush = TryFindResource("MaterialDesignPrimary") as Brush ?? Brushes.DodgerBlue;
            var dividerBrush = TryFindResource("MaterialDesignDivider") as Brush ?? Brushes.Gray;
            var bodyBrush = TryFindResource("MaterialDesignBody") as Brush ?? Brushes.White;
            var cardBrush = TryFindResource("MaterialDesignCardBackground") as Brush ?? Brushes.Black;

            // 1. Render Edges (Cubic Bezier + Arrowhead + Label)
            foreach (var edge in layout.Edges)
            {
                if (!posMap.TryGetValue(edge.SourceId, out var src) || !posMap.TryGetValue(edge.TargetId, out var dst))
                    continue;

                bool isHighlighted = !string.IsNullOrEmpty(SelectedNodeId) &&
                    (edge.SourceId.Equals(SelectedNodeId, StringComparison.OrdinalIgnoreCase) ||
                     edge.TargetId.Equals(SelectedNodeId, StringComparison.OrdinalIgnoreCase));

                bool isBackEdge = src.X >= dst.X;
                Point start = isBackEdge
                    ? new Point(src.X + src.Width / 2.0, src.Y)
                    : new Point(src.X + src.Width, src.Y + src.Height / 2.0);
                Point end = isBackEdge
                    ? new Point(dst.X + dst.Width / 2.0, dst.Y)
                    : new Point(dst.X, dst.Y + dst.Height / 2.0);

                Point cp1, cp2;
                if (isBackEdge)
                {
                    double arc = 48.0;
                    cp1 = new Point(start.X, start.Y - arc);
                    cp2 = new Point(end.X, end.Y - arc);
                }
                else
                {
                    double dx = Math.Max(40, Math.Abs(end.X - start.X) * 0.5);
                    cp1 = new Point(start.X + dx, start.Y);
                    cp2 = new Point(end.X - dx, end.Y);
                }

                var fig = new PathFigure { StartPoint = start };
                fig.Segments.Add(new BezierSegment(cp1, cp2, end, true));
                var geom = new PathGeometry();
                geom.Figures.Add(fig);

                var edgeBrush = isHighlighted ? primaryBrush : bodyBrush;
                var path = new Path
                {
                    Data = geom,
                    Stroke = edgeBrush,
                    StrokeThickness = isHighlighted ? 2.2 : 1.3,
                    Opacity = isHighlighted ? 0.95 : 0.35
                };
                _canvas.Children.Add(path);

                // Arrowhead
                var tangent = end - cp2;
                if (tangent.Length < 0.001) tangent = new Vector(1, 0);
                tangent.Normalize();
                var perp = new Vector(-tangent.Y, tangent.X);
                var p1 = end - tangent * 8 + perp * 4;
                var p2 = end - tangent * 8 - perp * 4;

                var arrow = new Polygon
                {
                    Points = new PointCollection { end, p1, p2 },
                    Fill = edgeBrush,
                    Opacity = isHighlighted ? 0.95 : 0.45
                };
                _canvas.Children.Add(arrow);

                if (!string.IsNullOrWhiteSpace(edge.Label))
                {
                    var midX = (start.X + 3 * cp1.X + 3 * cp2.X + end.X) / 8.0;
                    var midY = (start.Y + 3 * cp1.Y + 3 * cp2.Y + end.Y) / 8.0;
                    var lbl = new TextBlock
                    {
                        Text = edge.Label,
                        FontSize = 10.5,
                        Foreground = bodyBrush,
                        Opacity = isHighlighted ? 0.9 : 0.55
                    };
                    Canvas.SetLeft(lbl, midX - 18);
                    Canvas.SetTop(lbl, midY - 14);
                    _canvas.Children.Add(lbl);
                }
            }

            // 2. Render Node Cards
            bool showLiveOverlay = LiveOverlayEnabled && SaveStateProvider is { HasActiveSave: true };
            DaedalusGraph? evalGraph = null;
            if (showLiveOverlay)
            {
                evalGraph = FullGraph ?? new DaedalusGraph
                {
                    Nodes = layout.Nodes.Select(p => p.Node).ToList(),
                    Edges = layout.Edges,
                    NodeById = layout.Nodes.Select(p => p.Node).ToDictionary(n => n.Id, StringComparer.OrdinalIgnoreCase)
                };
            }

            foreach (var pNode in layout.Nodes)
            {
                var node = pNode.Node;
                bool isSelected = !string.IsNullOrEmpty(SelectedNodeId) &&
                    node.Id.Equals(SelectedNodeId, StringComparison.OrdinalIgnoreCase);

                DaedalusNodeLiveState? liveState = (showLiveOverlay && evalGraph != null)
                    ? _liveEvaluator.Evaluate(evalGraph, node, SaveStateProvider!)
                    : null;
                bool hasLiveStatus = liveState is { Status: not DaedalusNodeLiveStatus.Unknown };

                var accentBrush = GetKindBrush(node.Kind);
                var liveBrush = hasLiveStatus ? GetLiveStatusBrush(liveState!.Status) : null;
                var stripeBrush = liveBrush ?? accentBrush;

                var border = new Border
                {
                    Width = pNode.Width,
                    Height = pNode.Height,
                    CornerRadius = new CornerRadius(8),
                    Background = cardBrush,
                    BorderBrush = isSelected ? primaryBrush : (liveBrush ?? dividerBrush),
                    BorderThickness = new Thickness(isSelected ? 2.4 : (hasLiveStatus ? 1.8 : 1.2)),
                    Opacity = hasLiveStatus && liveState!.Status == DaedalusNodeLiveStatus.Locked && !isSelected ? 0.74 : 1.0,
                    Cursor = Cursors.Hand,
                    ClipToBounds = true
                };

                if (hasLiveStatus && !string.IsNullOrWhiteSpace(liveState!.UnmetPrerequisiteSummary))
                    border.ToolTip = liveState.UnmetPrerequisiteSummary;

                var rootGrid = new Grid();
                if (liveBrush is SolidColorBrush scb)
                {
                    rootGrid.Background = new SolidColorBrush(Color.FromArgb(26, scb.Color.R, scb.Color.G, scb.Color.B));
                }
                rootGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(4) });
                rootGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

                var stripe = new Border { Background = stripeBrush };
                Grid.SetColumn(stripe, 0);
                rootGrid.Children.Add(stripe);

                var content = new StackPanel { Margin = new Thickness(8, 5, 8, 5), VerticalAlignment = VerticalAlignment.Center };
                Grid.SetColumn(content, 1);

                var headerRow = new StackPanel { Orientation = Orientation.Horizontal };
                headerRow.Children.Add(new PackIcon
                {
                    Kind = GetKindIcon(node.Kind),
                    Width = 14,
                    Height = 14,
                    Foreground = stripeBrush,
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(0, 0, 5, 0)
                });
                headerRow.Children.Add(new TextBlock
                {
                    Text = node.Label,
                    FontSize = 12.5,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = bodyBrush,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                    MaxWidth = pNode.Width - 36
                });
                content.Children.Add(headerRow);

                if (!string.IsNullOrWhiteSpace(node.Subtitle))
                {
                    content.Children.Add(new TextBlock
                    {
                        Text = node.Subtitle,
                        FontSize = 10.5,
                        Foreground = bodyBrush,
                        Opacity = 0.68,
                        TextTrimming = TextTrimming.CharacterEllipsis,
                        Margin = new Thickness(0, 1, 0, 0)
                    });
                }

                // Live Save Overlay Badge
                if (hasLiveStatus && liveBrush != null)
                {
                    string badgeText = FormatLiveBadgeText(node.Kind, liveState!);
                    var badge = new Border
                    {
                        CornerRadius = new CornerRadius(4),
                        Background = liveBrush,
                        Padding = new Thickness(5, 1, 5, 1),
                        Margin = new Thickness(0, 3, 0, 0),
                        HorizontalAlignment = HorizontalAlignment.Left,
                        Child = new TextBlock
                        {
                            Text = badgeText,
                            FontSize = 10,
                            FontWeight = FontWeights.SemiBold,
                            Foreground = Brushes.White
                        }
                    };
                    content.Children.Add(badge);
                }

                rootGrid.Children.Add(content);
                border.Child = rootGrid;

                border.MouseLeftButtonDown += (_, args) =>
                {
                    args.Handled = true;
                    if (args.ClickCount >= 2)
                        NodeDoubleClicked?.Invoke(node);
                    else
                        NodeSelected?.Invoke(node);
                };

                border.MouseRightButtonDown += (_, args) =>
                {
                    args.Handled = true;
                    NodeSelected?.Invoke(node);
                };

                border.ContextMenu = BuildNodeContextMenu(node);

                Canvas.SetLeft(border, pNode.X);
                Canvas.SetTop(border, pNode.Y);
                _canvas.Children.Add(border);
                _nodeBorders[node.Id] = border;
            }
        }

        private ContextMenu BuildNodeContextMenu(DaedalusGraphNode node)
        {
            var menu = new ContextMenu();

            var focusItem = new MenuItem
            {
                Icon = new PackIcon { Kind = PackIconKind.CrosshairsGps, Width = 16, Height = 16 }
            };
            focusItem.SetResourceReference(HeaderedItemsControl.HeaderProperty, "DaedalusContextFocusCenter");
            focusItem.Click += (_, _) => NodeDoubleClicked?.Invoke(node);
            menu.Items.Add(focusItem);

            var codeItem = new MenuItem
            {
                Icon = new PackIcon { Kind = PackIconKind.CodeBraces, Width = 16, Height = 16 }
            };
            codeItem.SetResourceReference(HeaderedItemsControl.HeaderProperty, "DaedalusContextShowCode");
            codeItem.Click += (_, _) => NodeCodePreviewRequested?.Invoke(node);
            menu.Items.Add(codeItem);

            if (!string.IsNullOrWhiteSpace(node.LinkedSaveVariableName))
            {
                var backtrackItem = new MenuItem
                {
                    Icon = new PackIcon { Kind = PackIconKind.SourceBranch, Width = 16, Height = 16 }
                };
                backtrackItem.SetResourceReference(HeaderedItemsControl.HeaderProperty, "DaedalusBacktrackAction");
                backtrackItem.Click += (_, _) => NodeBacktrackRequested?.Invoke(node);
                menu.Items.Add(backtrackItem);

                if (SaveStateProvider?.HasActiveSave == true)
                {
                    var openEditorItem = new MenuItem
                    {
                        Icon = new PackIcon { Kind = PackIconKind.OpenInNew, Width = 16, Height = 16 }
                    };
                    openEditorItem.SetResourceReference(HeaderedItemsControl.HeaderProperty, "DaedalusInspectorOpenInEditor");
                    openEditorItem.Click += (_, _) => NodeOpenInSaveEditorRequested?.Invoke(node);
                    menu.Items.Add(openEditorItem);
                }
            }

            return menu;
        }

        private Brush GetLiveStatusBrush(DaedalusNodeLiveStatus status) => status switch
        {
            DaedalusNodeLiveStatus.Completed => TryFindResource("StatusSuccessBrush") as Brush ?? new SolidColorBrush(Color.FromRgb(0x22, 0xC5, 0x5E)),
            DaedalusNodeLiveStatus.Running => TryFindResource("StatusRunningBrush") as Brush ?? new SolidColorBrush(Color.FromRgb(0x3B, 0x82, 0xF6)),
            DaedalusNodeLiveStatus.Available => TryFindResource("StatusModifiedBrush") as Brush ?? new SolidColorBrush(Color.FromRgb(0xF5, 0x9E, 0x0B)),
            DaedalusNodeLiveStatus.Failed => TryFindResource("StatusFailedBrush") as Brush ?? new SolidColorBrush(Color.FromRgb(0xEF, 0x44, 0x44)),
            _ => TryFindResource("StatusNeutralBrush") as Brush ?? new SolidColorBrush(Color.FromRgb(0x6B, 0x72, 0x80))
        };

        private static string FormatLiveBadgeText(DaedalusNodeKind kind, DaedalusNodeLiveState liveState)
        {
            int val = liveState.RawValue ?? 0;

            if (kind == DaedalusNodeKind.Quest)
            {
                string statusText = liveState.Status switch
                {
                    DaedalusNodeLiveStatus.Completed => ResourceServices.GetString("DaedalusLiveStatusCompleted"),
                    DaedalusNodeLiveStatus.Running => ResourceServices.GetString("DaedalusLiveStatusRunning"),
                    DaedalusNodeLiveStatus.Failed => ResourceServices.GetString("DaedalusLiveStatusFailed"),
                    _ => ResourceServices.GetString("DaedalusLiveStatusLocked")
                };
                return $"MIS = {val} · {statusText}";
            }

            if (kind == DaedalusNodeKind.Dialog)
            {
                string statusText = liveState.Status switch
                {
                    DaedalusNodeLiveStatus.Completed => ResourceServices.GetString("DaedalusLiveStatusSpoken"),
                    DaedalusNodeLiveStatus.Available => ResourceServices.GetString("DaedalusLiveStatusAvailable"),
                    DaedalusNodeLiveStatus.Failed => ResourceServices.GetString("DaedalusLiveStatusFailed"),
                    _ => ResourceServices.GetString("DaedalusLiveStatusLocked")
                };
                return $"DIA = {val} · {statusText}";
            }

            return $"Val = {val}";
        }

        private Brush GetKindBrush(DaedalusNodeKind kind) => kind switch
        {
            DaedalusNodeKind.Quest => TryFindResource("StatusRunningBrush") as Brush ?? Brushes.DodgerBlue,
            DaedalusNodeKind.Dialog => TryFindResource("StatusModifiedBrush") as Brush ?? Brushes.Orange,
            DaedalusNodeKind.Npc => TryFindResource("StatusSuccessBrush") as Brush ?? Brushes.MediumSeaGreen,
            DaedalusNodeKind.LogTopic => new SolidColorBrush(Color.FromRgb(168, 85, 247)),
            DaedalusNodeKind.Item => new SolidColorBrush(Color.FromRgb(20, 184, 166)),
            _ => TryFindResource("StatusNeutralBrush") as Brush ?? Brushes.Gray
        };

        private static PackIconKind GetKindIcon(DaedalusNodeKind kind) => kind switch
        {
            DaedalusNodeKind.Quest => PackIconKind.FlagOutline,
            DaedalusNodeKind.Dialog => PackIconKind.MessageTextOutline,
            DaedalusNodeKind.Npc => PackIconKind.AccountOutline,
            DaedalusNodeKind.LogTopic => PackIconKind.BookOpenPageVariantOutline,
            DaedalusNodeKind.Item => PackIconKind.Sword,
            _ => PackIconKind.Variable
        };
    }
}
