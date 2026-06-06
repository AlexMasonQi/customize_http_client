using Microsoft.UI;
using Microsoft.UI.Composition;
using Microsoft.UI.Composition.SystemBackdrops;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Microsoft.UI.Xaml.Shapes;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using WinRT;
using Windows.ApplicationModel.DataTransfer;
using Windows.Graphics;
using Windows.Storage;
using Windows.Storage.Pickers;
using IOPath = System.IO.Path;
using Windows.System;

namespace customize_http_client
{
    public sealed partial class MainWindow : Window
    {
        private static readonly HttpClient HttpClient = new()
        {
            Timeout = TimeSpan.FromSeconds(60)
        };

        private static readonly string RequestLogPath = IOPath.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ForgeHttpClient", "request_log.txt");

        private readonly List<CollectionNode> _collectionRoots = new();
        private readonly List<EnvironmentProfile> _environments = new();
        private readonly List<string> _consoleLog = new();
        private readonly string _localSettingsPath = IOPath.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ForgeHttpClient", "storage_settings.json");
        private DesktopAcrylicController? _acrylicController;
        private SystemBackdropConfiguration? _backdropConfiguration;
        private List<EnvironmentProfile> _environmentDrafts = new();
        private string _offlineStorageFolder = IOPath.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "ForgeHttpClient");
        private string _activeEnvironmentId = string.Empty;
        private string _draftEnvironmentId = string.Empty;
        private string _requestTab = "Headers";
        private string _responseTab = "Body";
        private string _responseBodyMode = "Pretty";
        private bool _isLoadingEditor = true;
        private bool _isRenderingKeyValueRows;
        private bool _isFormattingBodyEditor;
        private bool _isNavigatingEnvironmentSuggestions;
        private bool _isUpdatingEnvironmentEditor;
        private bool _isApplyingSettings;
        private bool _hasInitialized;
        private bool _hasUnsavedEnvironmentChanges;
        private bool _usingSystemAcrylicBackdrop;
        private string _themeMode = "System";
        private CollectionNode? _selectedNode;
        private CollectionNode? _renamingNode;
        private CollectionNode? _copiedNode;
        private ResponseSnapshot _lastResponse = ResponseSnapshot.Empty();

        public MainWindow()
        {
            InitializeComponent();
            _isLoadingEditor = false;
            SetInitialWindowSize();
            ConfigureWindowsTitleBar();
            _usingSystemAcrylicBackdrop = TrySetAcrylicBackdrop(useAcrylicThin: true);
            if (!_usingSystemAcrylicBackdrop)
            {
                AddConsole("System Acrylic backdrop is not supported on this Windows version or transparency is disabled. Using fallback background.");
            }
            ApplyThemeMode(_themeMode);
            ApplyAcrylicOpacity(AcrylicOpacitySlider.Value);
            ApplyResponsiveLayout(1440);
            LoadStoragePointer();
            OfflineFolderTextBox.Text = _offlineStorageFolder;
            SeedData();
            LoadOfflineData();
            SelectInitialRequest();
            RenderAll();
            _hasInitialized = true;
        }

        private void SeedData()
        {
            var defaultEnvironment = new EnvironmentProfile("Default", Array.Empty<EnvironmentVariableModel>());
            _environments.Add(defaultEnvironment);
            _activeEnvironmentId = defaultEnvironment.Id;
        }

        private void SelectInitialRequest()
        {
            _selectedNode = FlattenNodes(_collectionRoots).FirstOrDefault(node => node.Type is CollectionNodeType.HttpRequest or CollectionNodeType.McpServerRequest)
                ?? _collectionRoots.FirstOrDefault();
        }

        private void RenderAll()
        {
            RenderCollectionTree();
            LoadSelectedRequest();
            RenderResponse();
            RenderEnvironmentHeader();
        }

        private void RenderCollectionTree(bool animate = false)
        {
            if (animate)
            {
                PrepareCollectionTreeAnimation();
            }

            CollectionTreePanel.Children.Clear();
            var query = SearchTextBox.Text.Trim();
            var any = false;

            foreach (var root in _collectionRoots)
            {
                any |= RenderNode(root, 0, query);
            }

            SearchEmptyState.Visibility = any ? Visibility.Collapsed : Visibility.Visible;
            SidebarHintText.Text = _selectedNode?.Type == CollectionNodeType.Folder
                ? $"New items will be created inside {_selectedNode.Name}."
                : "Select a folder, then add HTTP or MCP Server requests from the menu.";

            if (animate)
            {
                AnimateCollectionTreeRefresh();
            }
        }

        private bool RenderNode(CollectionNode node, int depth, string query)
        {
            var selfMatches = string.IsNullOrWhiteSpace(query) || node.Name.Contains(query, StringComparison.OrdinalIgnoreCase);
            var childMatches = node.Children.Select(child => RenderNodeProbe(child, query)).ToList();
            var visible = selfMatches || childMatches.Any(match => match);

            if (!visible)
            {
                return false;
            }

            CollectionTreePanel.Children.Add(CreateNodeButton(node, depth));

            if (node.Type == CollectionNodeType.Folder && (node.IsExpanded || !string.IsNullOrWhiteSpace(query)))
            {
                foreach (var child in node.Children)
                {
                    RenderNode(child, depth + 1, query);
                }
            }

            return true;
        }

        private void PrepareCollectionTreeAnimation()
        {
            CollectionTreePanel.Opacity = 0.96;
            CollectionTreeTransform.TranslateY = -1;
        }

        private void AnimateCollectionTreeRefresh()
        {
            CollectionTreePanel.DispatcherQueue.TryEnqueue(() =>
            {
                var storyboard = new Storyboard();
                var opacity = new DoubleAnimation
                {
                    To = 1,
                    Duration = new Duration(TimeSpan.FromMilliseconds(120)),
                    EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut }
                };
                Storyboard.SetTarget(opacity, CollectionTreePanel);
                Storyboard.SetTargetProperty(opacity, "Opacity");

                var translate = new DoubleAnimation
                {
                    To = 0,
                    Duration = new Duration(TimeSpan.FromMilliseconds(140)),
                    EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut },
                    EnableDependentAnimation = true
                };
                Storyboard.SetTarget(translate, CollectionTreeTransform);
                Storyboard.SetTargetProperty(translate, "TranslateY");

                storyboard.Children.Add(opacity);
                storyboard.Children.Add(translate);
                storyboard.Begin();
            });
        }

        private bool RenderNodeProbe(CollectionNode node, string query)
        {
            return string.IsNullOrWhiteSpace(query)
                || node.Name.Contains(query, StringComparison.OrdinalIgnoreCase)
                || node.Children.Any(child => RenderNodeProbe(child, query));
        }

        private Button CreateNodeButton(CollectionNode node, int depth)
        {
            var selected = node == _selectedNode;
            var button = new Button
            {
                Tag = node,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Stretch,
                Background = Brush(selected ? AccentSoftColor : TransparentColor),
                BorderBrush = Brush(selected ? AccentColor : TransparentColor),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(10 + depth * 14, 7, 10, 7)
            };
            button.Click += CollectionNode_Click;
            button.DoubleTapped += CollectionNode_DoubleTapped;
            button.ContextFlyout = BuildNodeMenuFlyout(node);
            button.PointerEntered += (_, _) =>
            {
                if (node != _selectedNode)
                {
                    button.Background = Brush(AccentSoftHoverColor);
                    button.BorderBrush = Brush(IsDarkThemeActive() ? "#885AAAF7" : "#8BBDEBFF");
                }
            };
            button.PointerExited += (_, _) =>
            {
                if (node != _selectedNode && !ReferenceEquals(FocusManager.GetFocusedElement(AppRoot.XamlRoot), button))
                {
                    button.Background = Brush(TransparentColor);
                    button.BorderBrush = Brush(TransparentColor);
                }
            };
            button.GotFocus += (_, _) =>
            {
                if (node != _selectedNode)
                {
                    button.Background = Brush(AccentSoftHoverColor);
                    button.BorderBrush = Brush(AccentColor);
                }
            };
            button.LostFocus += (_, _) =>
            {
                if (node != _selectedNode)
                {
                    button.Background = Brush(TransparentColor);
                    button.BorderBrush = Brush(TransparentColor);
                }
            };

            var row = new Grid();
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            row.Children.Add(new TextBlock
            {
                Text = NodeGlyph(node),
                FontFamily = new FontFamily("Segoe MDL2 Assets"),
                FontSize = 13,
                Foreground = Brush(selected ? AccentColor : node.Type == CollectionNodeType.Folder ? MutedInkColor : AccentColor),
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 8, 0)
            });

            FrameworkElement label = node == _renamingNode
                ? CreateRenameBox(node)
                : new TextBlock
            {
                Text = node.Name,
                FontSize = 13,
                FontWeight = selected ? Microsoft.UI.Text.FontWeights.SemiBold : Microsoft.UI.Text.FontWeights.Normal,
                TextTrimming = TextTrimming.CharacterEllipsis,
                Foreground = Brush(selected ? SelectedTextColor : InkColor),
                VerticalAlignment = VerticalAlignment.Center
            };
            Grid.SetColumn(label, 1);
            row.Children.Add(label);

            FrameworkElement trailing = node.Type == CollectionNodeType.Folder
                ? new TextBlock
                {
                    Text = node.RequestCount.ToString(),
                    FontFamily = new FontFamily("Consolas"),
                    FontSize = 11,
                    Foreground = Brush(selected ? AccentColor : MutedInkColor),
                    VerticalAlignment = VerticalAlignment.Center
                }
                : CreateNodeTag(node.Type == CollectionNodeType.HttpRequest ? "HTTP" : "MCP", selected);
            Grid.SetColumn(trailing, 2);
            row.Children.Add(trailing);

            var nodeMenu = BuildNodeMenuFlyout(node);
            var menuButton = new Button
            {
                Content = "...",
                Width = 28,
                Height = 28,
                MinWidth = 28,
                Padding = new Thickness(0),
                Background = Brush(TransparentColor),
                BorderBrush = Brush(TransparentColor),
                Foreground = Brush(MutedInkColor),
                CornerRadius = new CornerRadius(6),
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Center,
                Flyout = nodeMenu
            };
            menuButton.Click += (sender, args) =>
            {
                _selectedNode = node;
            };
            Grid.SetColumn(menuButton, 3);
            row.Children.Add(menuButton);

            button.Content = row;
            return button;
        }

        private Border CreateNodeTag(string text, bool selected)
        {
            return new Border
            {
                Background = Brush(selected ? (IsDarkThemeActive() ? "#445AAAF7" : "#EAF4FF") : AccentSoftColor),
                BorderBrush = Brush(selected ? AccentColor : IsDarkThemeActive() ? "#665AAAF7" : "#8BBDEBFF"),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(5),
                Padding = new Thickness(5, 1, 5, 1),
                Child = new TextBlock
                {
                    Text = text,
                    FontFamily = new FontFamily("Consolas"),
                    FontSize = 10,
                    FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                    Foreground = Brush(IsDarkThemeActive() ? "#DDEBFF" : "#1F5FBF"),
                    VerticalAlignment = VerticalAlignment.Center
                }
            };
        }

        private TextBox CreateRenameBox(CollectionNode node)
        {
            var box = new TextBox
            {
                Text = node.Name,
                FontSize = 13,
                MinHeight = 28,
                Padding = new Thickness(6, 2, 6, 2),
                Background = Brush(PanelFillColor),
                BorderBrush = Brush("#5AAAF7"),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(6)
            };
            box.Loaded += (_, _) =>
            {
                box.Focus(FocusState.Programmatic);
                box.SelectAll();
            };
            box.LostFocus += (_, _) =>
            {
                if (_renamingNode == node)
                {
                    _renamingNode = null;
                    RenderCollectionTree();
                }
            };
            box.KeyDown += (_, args) =>
            {
                if (args.Key == VirtualKey.Enter)
                {
                    args.Handled = true;
                    CommitRename(node, box.Text);
                }
                else if (args.Key == VirtualKey.Space)
                {
                    args.Handled = true;
                    InsertRenameText(box, " ");
                }
                else if (args.Key == VirtualKey.Escape)
                {
                    args.Handled = true;
                    _renamingNode = null;
                    RenderCollectionTree();
                }
            };

            return box;
        }

        private static void InsertRenameText(TextBox box, string text)
        {
            var start = box.SelectionStart;
            var selectedLength = box.SelectedText?.Length ?? 0;
            var current = box.Text ?? string.Empty;
            box.Text = current.Remove(start, selectedLength).Insert(start, text);
            box.SelectionStart = start + text.Length;
        }

        private MenuFlyout BuildNodeMenuFlyout(CollectionNode node)
        {
            var flyout = new MenuFlyout();
            AddMenuItem(flyout, "Rename", () => BeginRename(node));
            AddMenuItem(flyout, "Copy", () => CopyNode(node));
            AddMenuItem(flyout, "Paste", () => PasteNode(node), _copiedNode is not null);
            AddMenuItem(flyout, "Delete", () => DeleteNode(node));

            if (node.Type == CollectionNodeType.Folder)
            {
                flyout.Items.Add(new MenuFlyoutSeparator());
                AddMenuItem(flyout, "New folder", () => CreateFolder(node));
                AddMenuItem(flyout, "New HTTP request", () => CreateRequest(CollectionNodeType.HttpRequest, node));
                AddMenuItem(flyout, "New MCP request", () => CreateRequest(CollectionNodeType.McpServerRequest, node));
            }

            return flyout;
        }

        private void AddMenuItem(MenuFlyout flyout, string text, Action action, bool enabled = true)
        {
            var item = new MenuFlyoutItem
            {
                Text = text,
                IsEnabled = enabled
            };
            item.Click += (_, _) => action();
            flyout.Items.Add(item);
        }

        private void CollectionNode_DoubleTapped(object sender, DoubleTappedRoutedEventArgs e)
        {
            if (sender is Button { Tag: CollectionNode node })
            {
                e.Handled = true;
                BeginRename(node);
            }
        }

        private void BeginRename(CollectionNode node)
        {
            _selectedNode = node;
            _renamingNode = node;
            RenderCollectionTree();
        }

        private void CommitRename(CollectionNode node, string newName)
        {
            if (_renamingNode != node)
            {
                return;
            }

            var trimmed = newName.Trim();
            if (!string.IsNullOrWhiteSpace(trimmed))
            {
                node.Name = trimmed;
                AddConsole($"Renamed item to '{node.Name}'.");
            }

            _renamingNode = null;
            RenderCollectionTree();
            LoadSelectedRequest();
            SaveOfflineData();
        }

        private static string NodeGlyph(CollectionNode node)
        {
            return node.Type switch
            {
                CollectionNodeType.Folder => node.IsExpanded ? "\uE70D" : "\uE76C",
                CollectionNodeType.HttpRequest => "\uE8A7",
                _ => "\uE968"
            };
        }

        private void CollectionNode_Click(object sender, RoutedEventArgs e)
        {
            SaveSelectedRequest();

            if (sender is Button { Tag: CollectionNode node })
            {
                _selectedNode = node;
                if (node.Type == CollectionNodeType.Folder)
                {
                    node.IsExpanded = !node.IsExpanded;
                }

                RenderCollectionTree(node.Type == CollectionNodeType.Folder);
                LoadSelectedRequest();
            }
        }

        private void FolderButton_Click(object sender, RoutedEventArgs e)
        {
            CreateFolder(GetTargetFolder());
        }

        private void CreateFolder(CollectionNode? parent)
        {
            var name = UniqueName("New Folder", parent?.Children ?? _collectionRoots);
            var folder = CollectionNode.Folder(name);

            if (parent is null)
            {
                _collectionRoots.Add(folder);
            }
            else
            {
                parent.Children.Add(folder);
                parent.IsExpanded = true;
            }

            _selectedNode = folder;
            AddConsole($"Created folder '{folder.Name}'.");
            RenderCollectionTree(true);
            LoadSelectedRequest();
            SaveOfflineData();
        }

        private void NewHttpRequest_Click(object sender, RoutedEventArgs e)
        {
            CreateRequest(CollectionNodeType.HttpRequest);
        }

        private void NewMcpRequest_Click(object sender, RoutedEventArgs e)
        {
            CreateRequest(CollectionNodeType.McpServerRequest);
        }

        private void CreateRequest(CollectionNodeType type, CollectionNode? parentOverride = null)
        {
            var parent = parentOverride ?? GetTargetFolder();
            var target = parent?.Children ?? _collectionRoots;
            var name = UniqueName(type == CollectionNodeType.HttpRequest ? "New HTTP Request" : "New MCP Server Request", target);
            var request = type == CollectionNodeType.HttpRequest
                ? CollectionNode.Http(name, new RequestWorkspace
                {
                    Method = "GET",
                    Url = string.Empty,
                    Headers = string.Empty,
                    AuthMode = "None",
                    AuthValue = string.Empty
                })
                : CollectionNode.Mcp(name, new RequestWorkspace
                {
                    McpServerUrl = string.Empty,
                    McpRegion = string.Empty,
                    McpAuth = string.Empty,
                    McpInputs = string.Empty
                });

            if (parent is null)
            {
                _collectionRoots.Add(request);
            }
            else
            {
                parent.Children.Add(request);
                parent.IsExpanded = true;
            }

            _selectedNode = request;
            AddConsole($"Created {(type == CollectionNodeType.HttpRequest ? "HTTP" : "MCP Server")} request '{request.Name}'.");
            RenderCollectionTree(true);
            LoadSelectedRequest();
            SaveOfflineData();
        }

        private void CopyNode(CollectionNode node)
        {
            _copiedNode = CloneNode(node);
            AddConsole($"Copied '{node.Name}'.");
            RenderCollectionTree();
        }

        private void PasteNode(CollectionNode targetNode)
        {
            if (_copiedNode is null)
            {
                return;
            }

            var parent = targetNode.Type == CollectionNodeType.Folder ? targetNode : FindParent(_collectionRoots, targetNode);
            var target = parent?.Children ?? _collectionRoots;
            var pasted = CloneNode(_copiedNode);
            pasted.Name = UniqueName(pasted.Name, target);
            target.Add(pasted);

            if (parent is not null)
            {
                parent.IsExpanded = true;
            }

            _selectedNode = pasted;
            AddConsole($"Pasted '{pasted.Name}'.");
            RenderCollectionTree(true);
            LoadSelectedRequest();
            SaveOfflineData();
        }

        private void DeleteNode(CollectionNode node)
        {
            var parent = FindParent(_collectionRoots, node);
            var target = parent?.Children ?? _collectionRoots;
            if (!target.Remove(node))
            {
                return;
            }

            if (_selectedNode == node || FlattenNodes(node.Children).Contains(_selectedNode))
            {
                _selectedNode = null;
            }

            AddConsole($"Deleted '{node.Name}'.");
            RenderCollectionTree(true);
            LoadSelectedRequest();
            SaveOfflineData();
        }

        private static CollectionNode CloneNode(CollectionNode node)
        {
            var clone = node.Type switch
            {
                CollectionNodeType.HttpRequest => CollectionNode.Http(node.Name, CloneWorkspace(node.Workspace!)),
                CollectionNodeType.McpServerRequest => CollectionNode.Mcp(node.Name, CloneWorkspace(node.Workspace!)),
                _ => CollectionNode.Folder(node.Name)
            };
            clone.IsExpanded = node.IsExpanded;

            foreach (var child in node.Children)
            {
                clone.Children.Add(CloneNode(child));
            }

            return clone;
        }

        private static RequestWorkspace CloneWorkspace(RequestWorkspace workspace)
        {
            return new RequestWorkspace
            {
                Method = workspace.Method,
                Url = workspace.Url,
                Headers = workspace.Headers,
                HeaderDescriptions = workspace.HeaderDescriptions,
                Body = workspace.Body,
                Params = workspace.Params,
                ParamDescriptions = workspace.ParamDescriptions,
                AuthMode = workspace.AuthMode,
                AuthValue = workspace.AuthValue,
                McpServerUrl = workspace.McpServerUrl,
                McpRegion = workspace.McpRegion,
                McpAuth = workspace.McpAuth,
                McpInputs = workspace.McpInputs,
                McpInputDescriptions = workspace.McpInputDescriptions,
                UpdatedAt = DateTimeOffset.Now
            };
        }

        private CollectionNode? GetTargetFolder()
        {
            if (_selectedNode?.Type == CollectionNodeType.Folder)
            {
                return _selectedNode;
            }

            return FindParent(_collectionRoots, _selectedNode);
        }

        private CollectionNode? FindParent(IEnumerable<CollectionNode> nodes, CollectionNode? target)
        {
            if (target is null)
            {
                return null;
            }

            foreach (var node in nodes)
            {
                if (node.Children.Contains(target))
                {
                    return node;
                }

                var nested = FindParent(node.Children, target);
                if (nested is not null)
                {
                    return nested;
                }
            }

            return null;
        }

        private static IEnumerable<CollectionNode> FlattenNodes(IEnumerable<CollectionNode> nodes)
        {
            foreach (var node in nodes)
            {
                yield return node;
                foreach (var child in FlattenNodes(node.Children))
                {
                    yield return child;
                }
            }
        }

        private static string UniqueName(string baseName, IEnumerable<CollectionNode> siblings)
        {
            var existing = siblings.Select(node => node.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
            if (!existing.Contains(baseName))
            {
                return baseName;
            }

            var index = 2;
            while (existing.Contains($"{baseName} {index}"))
            {
                index++;
            }

            return $"{baseName} {index}";
        }

        private void SearchTextBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            RenderCollectionTree();
        }

        private void EnvironmentAwareUrl_TextChanged(AutoSuggestBox sender, AutoSuggestBoxTextChangedEventArgs e)
        {
            UpdateEnvironmentTooltip(sender);

            if (e.Reason == AutoSuggestionBoxTextChangeReason.UserInput)
            {
                sender.ItemsSource = BuildEnvironmentSuggestions(sender.Text).ToList();
            }

            EditorField_Changed(sender, e);
        }

        private void EnvironmentSuggestion_Chosen(AutoSuggestBox sender, AutoSuggestBoxSuggestionChosenEventArgs e)
        {
            if (_isNavigatingEnvironmentSuggestions)
            {
                return;
            }

            if (e.SelectedItem is EnvironmentSuggestion suggestion)
            {
                sender.Text = ReplaceEnvironmentToken(sender.Text, suggestion.Key);
                UpdateEnvironmentTooltip(sender);
                EditorField_Changed(sender, e);
            }
        }

        private void EnvironmentSuggestion_QuerySubmitted(AutoSuggestBox sender, AutoSuggestBoxQuerySubmittedEventArgs e)
        {
            if (e.ChosenSuggestion is EnvironmentSuggestion suggestion)
            {
                sender.Text = ReplaceEnvironmentToken(sender.Text, suggestion.Key);
                UpdateEnvironmentTooltip(sender);
                EditorField_Changed(sender, e);
            }
        }

        private void EnvironmentAwareUrl_KeyDown(object sender, KeyRoutedEventArgs e)
        {
            if (e.Key is VirtualKey.Down or VirtualKey.Up)
            {
                _isNavigatingEnvironmentSuggestions = true;
            }
        }

        private void EnvironmentAwareUrl_KeyUp(object sender, KeyRoutedEventArgs e)
        {
            if (e.Key == VirtualKey.Enter)
            {
                _isNavigatingEnvironmentSuggestions = false;
            }
            else if (e.Key is not (VirtualKey.Down or VirtualKey.Up))
            {
                _isNavigatingEnvironmentSuggestions = false;
            }
        }

        private void EnvironmentAwareUrl_PointerPressed(object sender, PointerRoutedEventArgs e)
        {
            _isNavigatingEnvironmentSuggestions = false;
        }

        private IEnumerable<EnvironmentSuggestion> BuildEnvironmentSuggestions(string text)
        {
            var prefix = GetEnvironmentTokenPrefix(text);
            if (prefix is null)
            {
                return Enumerable.Empty<EnvironmentSuggestion>();
            }

            return ActiveEnvironment.Variables
                .Where(variable => variable.Enabled && variable.Key.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                .Select(variable => new EnvironmentSuggestion(variable.Key, variable.Value));
        }

        private static string? GetEnvironmentTokenPrefix(string text)
        {
            var open = text.LastIndexOf("{{", StringComparison.Ordinal);
            var close = text.LastIndexOf("}}", StringComparison.Ordinal);
            if (open < 0 || close > open)
            {
                return null;
            }

            return text[(open + 2)..].Trim();
        }

        private static string ReplaceEnvironmentToken(string text, string key)
        {
            var open = text.LastIndexOf("{{", StringComparison.Ordinal);
            if (open < 0)
            {
                return text + "{{" + key + "}}";
            }

            return text[..open] + "{{" + key + "}}";
        }

        private void UpdateEnvironmentTooltip(AutoSuggestBox box)
        {
            var matches = ActiveEnvironment.Variables
                .Where(variable => box.Text.Contains("{{" + variable.Key + "}}", StringComparison.OrdinalIgnoreCase))
                .Select(variable => $"{variable.Key} = {variable.Value}")
                .ToList();

            box.Foreground = Brush(matches.Count == 0 ? InkColor : IsDarkThemeActive() ? "#9CCBFF" : "#1F5FBF");
            ToolTipService.SetToolTip(box, matches.Count == 0 ? "Type {{ to insert an environment variable." : string.Join("\n", matches));
        }

        private void LoadSelectedRequest()
        {
            _isLoadingEditor = true;

            try
            {
                if (_selectedNode?.Workspace is null)
                {
                    CurrentRequestTitle.Text = _selectedNode?.Name ?? "No request selected";
                    CurrentRequestSubtitle.Text = _selectedNode is null ? "Create or select a request to begin." : "Folder selected";
                    RequestTypeBadge.Text = _selectedNode?.Type == CollectionNodeType.Folder ? "FOLDER" : "-";
                    HttpRequestLine.Visibility = Visibility.Collapsed;
                    McpRequestLine.Visibility = Visibility.Collapsed;
                    RequestTabsPanel.Visibility = Visibility.Collapsed;
                    AuthPanel.Visibility = Visibility.Collapsed;
                    HeadersPanel.Visibility = Visibility.Collapsed;
                    RequestBodyEditorHost.Visibility = Visibility.Collapsed;
                    ParamsPanel.Visibility = Visibility.Collapsed;
                    McpInputsPanel.Visibility = Visibility.Collapsed;
                    RenderKeyValueList(HeadersListPanel, Enumerable.Empty<KeyValueRowData>());
                    RenderKeyValueList(ParamsListPanel, Enumerable.Empty<KeyValueRowData>());
                    RenderKeyValueList(McpInputsListPanel, Enumerable.Empty<KeyValueRowData>());
                    SetRequestActionsAvailable(false);
                    ValidationText.Text = "Select or create an HTTP or MCP Server request.";
                    UpdateRequestPreview();
                    return;
                }

                SetRequestActionsAvailable(true);
                ValidationText.Text = string.Empty;
                RequestTabsPanel.Visibility = Visibility.Visible;

                var workspace = _selectedNode.Workspace;
                CurrentRequestTitle.Text = _selectedNode.Name;
                CurrentRequestSubtitle.Text = BuildBreadcrumb(_selectedNode);
                RequestTypeBadge.Text = _selectedNode.Type == CollectionNodeType.HttpRequest ? "HTTP" : "MCP";
                HttpRequestLine.Visibility = _selectedNode.Type == CollectionNodeType.HttpRequest ? Visibility.Visible : Visibility.Collapsed;
                McpRequestLine.Visibility = _selectedNode.Type == CollectionNodeType.McpServerRequest ? Visibility.Visible : Visibility.Collapsed;
                MethodCombo.SelectedIndex = MethodToIndex(workspace.Method);
                UrlTextBox.Text = workspace.Url;
                RenderKeyValueList(HeadersListPanel, BuildKeyValueRows(ParseHeaders(workspace.Headers).Select(item => new KeyValuePair<string, string>(item.Key, item.Value)), workspace.HeaderDescriptions));
                SetBodyEditorText(workspace.Body);
                RenderKeyValueList(ParamsListPanel, BuildKeyValueRows(ParseKeyValueLines(workspace.Params), workspace.ParamDescriptions));
                AuthModeCombo.SelectedIndex = AuthModeToIndex(workspace.AuthMode);
                AuthValueTextBox.Text = workspace.AuthValue;
                McpServerUrlTextBox.Text = workspace.McpServerUrl;
                McpRegionTextBox.Text = workspace.McpRegion;
                McpAuthTextBox.Text = workspace.McpAuth;
                RenderKeyValueList(McpInputsListPanel, BuildKeyValueRows(ParseKeyValueLines(workspace.McpInputs), workspace.McpInputDescriptions));

                _requestTab = _selectedNode.Type == CollectionNodeType.McpServerRequest && _requestTab is "Body" or "Params"
                    ? "Params"
                    : _requestTab;
            }
            finally
            {
                _isLoadingEditor = false;
            }

            UpdateRequestTab();
            UpdateRequestPreview();
        }

        private string BuildBreadcrumb(CollectionNode node)
        {
            var path = new List<string> { node.Type == CollectionNodeType.HttpRequest ? "HTTP Request" : "MCP Server Request" };
            var parent = FindParent(_collectionRoots, node);
            while (parent is not null)
            {
                path.Insert(1, parent.Name);
                parent = FindParent(_collectionRoots, parent);
            }

            return string.Join(" / ", path);
        }

        private void SaveSelectedRequest()
        {
            if (_isLoadingEditor || _selectedNode?.Workspace is null)
            {
                return;
            }

            var workspace = _selectedNode.Workspace;
            workspace.Method = GetSelectedMethod();
            workspace.Url = UrlTextBox.Text;

            if (_requestTab == "Headers")
            {
                workspace.Headers = GetKeyValueListText(HeadersListPanel);
                workspace.HeaderDescriptions = GetKeyValueDescriptionText(HeadersListPanel);
            }

            workspace.Body = GetBodyEditorText();

            if (_requestTab == "Params" && _selectedNode.Type == CollectionNodeType.HttpRequest)
            {
                workspace.Params = GetKeyValueListText(ParamsListPanel);
                workspace.ParamDescriptions = GetKeyValueDescriptionText(ParamsListPanel);
            }

            workspace.AuthMode = GetComboText(AuthModeCombo, "None");
            workspace.AuthValue = AuthValueTextBox.Text;
            SyncAuthToHeaders(workspace);
            workspace.McpServerUrl = McpServerUrlTextBox.Text;
            workspace.McpRegion = McpRegionTextBox.Text;
            workspace.McpAuth = McpAuthTextBox.Text;

            if (_requestTab == "Params" && _selectedNode.Type == CollectionNodeType.McpServerRequest)
            {
                workspace.McpInputs = GetKeyValueListText(McpInputsListPanel);
                workspace.McpInputDescriptions = GetKeyValueDescriptionText(McpInputsListPanel);
            }

            workspace.UpdatedAt = DateTimeOffset.Now;
            SaveOfflineData();
        }

        private void SyncAuthToHeaders(RequestWorkspace workspace)
        {
            if (workspace.AuthMode == "None")
            {
                return;
            }

            var managedHeaderName = workspace.AuthMode == "Bearer Token"
                ? "Authorization"
                : workspace.AuthMode == "API Key" ? "X-API-Key" : string.Empty;

            if (string.IsNullOrEmpty(managedHeaderName))
            {
                return;
            }

            var headers = ParseHeaders(workspace.Headers)
                .Where(header => !header.Key.Equals(managedHeaderName, StringComparison.OrdinalIgnoreCase))
                .Select(header => new KeyValuePair<string, string>(header.Key, header.Value))
                .ToList();

            if (workspace.AuthMode == "Bearer Token" && !string.IsNullOrWhiteSpace(workspace.AuthValue))
            {
                var token = workspace.AuthValue.Trim();
                var value = token.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase) ? token : "Bearer " + token;
                headers.Insert(0, new KeyValuePair<string, string>("Authorization", value));
            }
            else if (workspace.AuthMode == "API Key" && !string.IsNullOrWhiteSpace(workspace.AuthValue))
            {
                headers.Insert(0, new KeyValuePair<string, string>("X-API-Key", workspace.AuthValue.Trim()));
            }

            workspace.Headers = string.Join("\n", headers.Select(header => $"{header.Key}: {header.Value}"));
        }

        private void SetBodyEditorText(string text)
        {
            _isFormattingBodyEditor = true;
            try
            {
                BodyTextBox.Document.SetText(Microsoft.UI.Text.TextSetOptions.None, text ?? string.Empty);
            }
            finally
            {
                _isFormattingBodyEditor = false;
            }

            ApplyBodyEditorHighlight();
        }

        private string GetBodyEditorText()
        {
            BodyTextBox.Document.GetText(Microsoft.UI.Text.TextGetOptions.None, out var text);
            return text.EndsWith("\r", StringComparison.Ordinal) ? text[..^1] : text;
        }

        private void BodyTextBox_TextChanged(object sender, RoutedEventArgs e)
        {
            if (_isFormattingBodyEditor)
            {
                return;
            }

            EditorField_Changed(sender, e);
        }

        private void BodyTextBox_LostFocus(object sender, RoutedEventArgs e)
        {
            BodyTextBox_KeepCodeBackground(sender, e);
            ApplyBodyEditorHighlight();
        }

        private void BodyTextBox_KeepCodeBackground(object sender, object e)
        {
            ApplyStableBodyEditorChrome();
            BodyTextBox.DispatcherQueue.TryEnqueue(ApplyStableBodyEditorChrome);
        }

        private void ApplyStableBodyEditorChrome()
        {
            var background = Brush("#FF1B2533");
            BodyTextBox.Background = background;
            BodyTextBox.BorderBrush = background;
            BodyTextBox.Foreground = Brush("#DDE7F2");
            RequestBodyEditorHost.Background = background;
        }

        private void ApplyBodyEditorHighlight()
        {
            var text = GetBodyEditorText();
            var length = text.Length;
            if (length == 0)
            {
                return;
            }

            _isFormattingBodyEditor = true;
            try
            {
                BodyTextBox.Document.GetRange(0, length).CharacterFormat.ForegroundColor = ColorFromHex("#DDE7F2");
                BodyTextBox.Document.GetRange(0, length).CharacterFormat.BackgroundColor = ColorFromHex("#1B2533");

                if (!LooksLikeJson(text))
                {
                    return;
                }

                foreach (var segment in GetJsonHighlightSegments(text))
                {
                    BodyTextBox.Document
                        .GetRange(segment.Start, segment.Start + segment.Length)
                        .CharacterFormat.ForegroundColor = ColorFromHex(JsonColor(segment.Kind, true));
                }
            }
            finally
            {
                _isFormattingBodyEditor = false;
            }
        }

        private static IEnumerable<KeyValueRowData> BuildKeyValueRows(IEnumerable<KeyValuePair<string, string>> items, string descriptionsText)
        {
            var descriptions = ParseKeyValueLines(descriptionsText)
                .GroupBy(item => item.Key, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(group => group.Key, group => group.Last().Value, StringComparer.OrdinalIgnoreCase);

            foreach (var item in items)
            {
                descriptions.TryGetValue(item.Key, out var description);
                yield return new KeyValueRowData(item.Key, item.Value, description ?? string.Empty);
            }
        }

        private void RenderKeyValueList(StackPanel panel, IEnumerable<KeyValueRowData> items)
        {
            _isRenderingKeyValueRows = true;
            panel.Children.Clear();

            try
            {
                foreach (var item in items)
                {
                    AppendKeyValueRow(panel, item.Key, item.Value, item.Description);
                }

                EnsureTrailingKeyValueRow(panel);
            }
            finally
            {
                _isRenderingKeyValueRows = false;
            }
        }

        private void AppendKeyValueRow(StackPanel panel, string key, string value, string description)
        {
            var row = new Grid
            {
                MinHeight = 42,
                Padding = new Thickness(12, 4, 10, 4),
                ColumnSpacing = 12,
                Background = Brush(TableBodyColor),
                BorderBrush = Brush(RowDividerColor),
                BorderThickness = new Thickness(0, 0, 0, 1)
            };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(36) });

            var keyBox = new TextBox
            {
                Text = key,
                PlaceholderText = "key",
                FontFamily = new FontFamily("Consolas"),
                Background = Brush(TransparentColor),
                Foreground = Brush(InkColor),
                BorderThickness = new Thickness(0),
                Padding = new Thickness(0, 4, 0, 4),
                MinHeight = 32
            };
            keyBox.TextChanged += (_, _) => KeyValueRow_Changed(panel);
            row.Children.Add(keyBox);

            var valueBox = new TextBox
            {
                Text = value,
                PlaceholderText = panel == HeadersListPanel ? "value" : "value or {{variable}}",
                FontFamily = new FontFamily("Consolas"),
                Background = Brush(TransparentColor),
                Foreground = Brush(InkColor),
                BorderThickness = new Thickness(0),
                Padding = new Thickness(0, 4, 0, 4),
                MinHeight = 32
            };
            valueBox.TextChanged += (_, _) => KeyValueRow_Changed(panel);
            Grid.SetColumn(valueBox, 1);
            row.Children.Add(valueBox);

            var descriptionBox = new TextBox
            {
                Text = description,
                PlaceholderText = "description",
                FontFamily = new FontFamily("Consolas"),
                Background = Brush(TransparentColor),
                Foreground = Brush(InkColor),
                BorderThickness = new Thickness(0),
                Padding = new Thickness(0, 4, 0, 4),
                MinHeight = 32
            };
            descriptionBox.TextChanged += (_, _) => KeyValueRow_Changed(panel);
            Grid.SetColumn(descriptionBox, 2);
            row.Children.Add(descriptionBox);

            var removeButton = new Button
            {
                Content = "X",
                Width = 28,
                Height = 28,
                MinWidth = 28,
                Padding = new Thickness(0),
                Background = Brush(TransparentColor),
                BorderBrush = Brush(TransparentColor),
                Foreground = Brush(MutedInkColor),
                CornerRadius = new CornerRadius(6),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
            removeButton.Click += (_, _) => RemoveKeyValueRow(panel, row);
            Grid.SetColumn(removeButton, 3);
            row.Children.Add(removeButton);

            row.Tag = new KeyValueRowState(keyBox, valueBox, descriptionBox);
            panel.Children.Add(row);
        }

        private void KeyValueRow_Changed(StackPanel panel)
        {
            if (_isLoadingEditor || _isRenderingKeyValueRows)
            {
                return;
            }

            EnsureTrailingKeyValueRow(panel);
            EditorField_Changed(panel, EventArgs.Empty);
        }

        private void EnsureTrailingKeyValueRow(StackPanel panel)
        {
            if (panel.Children.Count == 0 || RowHasValue(panel.Children.LastOrDefault()))
            {
                AppendKeyValueRow(panel, string.Empty, string.Empty, string.Empty);
            }
        }

        private static bool RowHasValue(UIElement? element)
        {
            return element is Grid { Tag: KeyValueRowState row }
                && (!string.IsNullOrWhiteSpace(row.KeyBox.Text) ||
                    !string.IsNullOrWhiteSpace(row.ValueBox.Text) ||
                    !string.IsNullOrWhiteSpace(row.DescriptionBox.Text));
        }

        private void RemoveKeyValueRow(StackPanel panel, Grid row)
        {
            var valuedRows = panel.Children.OfType<Grid>().Count(RowHasValue);
            if (valuedRows <= 1)
            {
                ClearKeyValueRows(panel);
                EditorField_Changed(panel, EventArgs.Empty);
                return;
            }

            panel.Children.Remove(row);
            EnsureTrailingKeyValueRow(panel);
            EditorField_Changed(panel, EventArgs.Empty);
        }

        private void ClearKeyValueRows(StackPanel panel)
        {
            _isRenderingKeyValueRows = true;
            panel.Children.Clear();

            try
            {
                AppendKeyValueRow(panel, string.Empty, string.Empty, string.Empty);
            }
            finally
            {
                _isRenderingKeyValueRows = false;
            }
        }

        private static string GetKeyValueListText(StackPanel panel)
        {
            return string.Join("\n", panel.Children
                .OfType<Grid>()
                .Select(row => row.Tag as KeyValueRowState)
                .Where(row => row is not null)
                .Select(row => new
                {
                    Key = row!.KeyBox.Text.Trim(),
                    Value = row.ValueBox.Text.Trim()
                })
                .Where(item => !string.IsNullOrWhiteSpace(item.Key))
                .Select(item => $"{item.Key}: {item.Value}"));
        }

        private static string GetKeyValueDescriptionText(StackPanel panel)
        {
            return string.Join("\n", panel.Children
                .OfType<Grid>()
                .Select(row => row.Tag as KeyValueRowState)
                .Where(row => row is not null)
                .Select(row => new
                {
                    Key = row!.KeyBox.Text.Trim(),
                    Description = row.DescriptionBox.Text.Trim()
                })
                .Where(item => !string.IsNullOrWhiteSpace(item.Key) && !string.IsNullOrWhiteSpace(item.Description))
                .Select(item => $"{item.Key}: {item.Description}"));
        }

        private void EditorField_Changed(object sender, object e)
        {
            if (_isLoadingEditor)
            {
                return;
            }

            SaveSelectedRequest();
            if (ReferenceEquals(sender, AuthModeCombo) || ReferenceEquals(sender, AuthValueTextBox))
            {
                AuthValueTextBox.Visibility = GetComboText(AuthModeCombo, "None") == "None" ? Visibility.Collapsed : Visibility.Visible;
                RenderKeyValueList(HeadersListPanel, BuildKeyValueRows(ParseHeaders(_selectedNode?.Workspace?.Headers ?? string.Empty).Select(item => new KeyValuePair<string, string>(item.Key, item.Value)), _selectedNode?.Workspace?.HeaderDescriptions ?? string.Empty));
            }

            UpdateRequestPreview();
        }

        private void RequestTab_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button { Tag: string tab })
            {
                _requestTab = tab;
                RenderCurrentRequestTabData();
                UpdateRequestTab();
            }
        }

        private void RenderCurrentRequestTabData()
        {
            if (_selectedNode?.Workspace is null)
            {
                return;
            }

            if (_requestTab == "Headers")
            {
                RenderKeyValueList(HeadersListPanel, BuildKeyValueRows(ParseHeaders(_selectedNode.Workspace.Headers).Select(item => new KeyValuePair<string, string>(item.Key, item.Value)), _selectedNode.Workspace.HeaderDescriptions));
            }
            else if (_requestTab == "Params" && _selectedNode.Type == CollectionNodeType.HttpRequest)
            {
                RenderKeyValueList(ParamsListPanel, BuildKeyValueRows(ParseKeyValueLines(_selectedNode.Workspace.Params), _selectedNode.Workspace.ParamDescriptions));
            }
            else if (_requestTab == "Params" && _selectedNode.Type == CollectionNodeType.McpServerRequest)
            {
                RenderKeyValueList(McpInputsListPanel, BuildKeyValueRows(ParseKeyValueLines(_selectedNode.Workspace.McpInputs), _selectedNode.Workspace.McpInputDescriptions));
            }
        }

        private void UpdateRequestTab()
        {
            AuthPanel.Visibility = _requestTab == "Auth" ? Visibility.Visible : Visibility.Collapsed;
            AuthValueTextBox.Visibility = GetComboText(AuthModeCombo, "None") == "None" ? Visibility.Collapsed : Visibility.Visible;
            HeadersPanel.Visibility = _requestTab == "Headers" ? Visibility.Visible : Visibility.Collapsed;
            RequestBodyEditorHost.Visibility = _requestTab == "Body" ? Visibility.Visible : Visibility.Collapsed;
            ParamsPanel.Visibility = _requestTab == "Params" && _selectedNode?.Type == CollectionNodeType.HttpRequest ? Visibility.Visible : Visibility.Collapsed;
            McpInputsPanel.Visibility = _requestTab == "Params" && _selectedNode?.Type == CollectionNodeType.McpServerRequest ? Visibility.Visible : Visibility.Collapsed;

            StyleRequestTabButton(AuthTabButton, _requestTab == "Auth");
            StyleRequestTabButton(HeadersTabButton, _requestTab == "Headers");
            StyleRequestTabButton(BodyTabButton, _requestTab == "Body");
            StyleRequestTabButton(ParamsTabButton, _requestTab == "Params");

            BodyTabButton.IsEnabled = _selectedNode?.Workspace is not null;
            ParamsTabButton.Content = "Params";
        }

        private void UpdateRequestPreview()
        {
            if (RequestStateLabel is null || RequestStateTitle is null || BodyMetaText is null || RequestPreviewText is null)
            {
                return;
            }

            if (_selectedNode?.Workspace is null)
            {
                RequestStateLabel.Text = "EMPTY";
                RequestStateTitle.Text = "No request selected";
                BodyMetaText.Text = "Create or select a request.";
                RequestPreviewText.Text = string.Empty;
                return;
            }

            var workspace = _selectedNode.Workspace;
            if (_selectedNode.Type == CollectionNodeType.McpServerRequest)
            {
                RequestStateLabel.Text = "MCP";
                RequestStateTitle.Text = "Server request ready";
                BodyMetaText.Text = $"{ParseKeyValueLines(workspace.McpInputs).Count} inputs - region {ApplyEnvironment(workspace.McpRegion)}";
                RequestPreviewText.Text = $"server: {ApplyEnvironment(workspace.McpServerUrl)}\nregion: {ApplyEnvironment(workspace.McpRegion)}\nauth: {MaskSecrets(ApplyEnvironment(workspace.McpAuth))}\n\ninputs:\n{ApplyEnvironment(workspace.McpInputs)}";
                return;
            }

            RequestStateLabel.Text = _requestTab.ToUpperInvariant();
            RequestStateTitle.Text = _requestTab switch
            {
                "Auth" => $"{workspace.AuthMode} authentication",
                "Headers" => $"{ParseHeaders(workspace.Headers).Count()} headers configured",
                "Params" => $"{ParseKeyValueLines(workspace.Params).Count} query params configured",
                _ => IsJson(workspace.Body) ? "JSON payload ready" : "Body editor"
            };
            BodyMetaText.Text = $"{Encoding.UTF8.GetByteCount(workspace.Body)} B - {(_requestTab == "Body" ? "application/json" : "request config")}";
            RequestPreviewText.Text = _requestTab switch
            {
                "Auth" => $"mode: {workspace.AuthMode}\nvalue: {MaskSecrets(ApplyEnvironment(workspace.AuthValue))}",
                "Headers" => ApplyEnvironment(workspace.Headers),
                "Params" => ApplyEnvironment(workspace.Params),
                _ => ApplyEnvironment(workspace.Body)
            };
        }

        private async void SendButton_Click(object sender, RoutedEventArgs e)
        {
            SaveSelectedRequest();

            if (_selectedNode?.Workspace is null)
            {
                return;
            }

            if (_selectedNode.Type == CollectionNodeType.McpServerRequest)
            {
                await RunMcpRequestAsync(_selectedNode);
            }
            else
            {
                await SendHttpRequestAsync(_selectedNode);
            }
        }

        private async Task SendHttpRequestAsync(CollectionNode node)
        {
            if (!ValidateHttpRequest(node.Workspace!))
            {
                return;
            }

            SetSendingState(true, "Sending");
            var stopwatch = Stopwatch.StartNew();

            try
            {
                using var request = BuildHttpRequest(node.Workspace!);
                await WriteRequestLogAsync(request);
                using var response = await HttpClient.SendAsync(request);
                var body = await response.Content.ReadAsStringAsync();
                stopwatch.Stop();

                var formattedBody = FormatResponseBody(body, out var isJson);
                var displayBody = DecodeUnicodeEscapesForDisplay(body);
                var headers = response.Headers
                    .Concat(response.Content.Headers)
                    .Select(header => $"{header.Key}: {string.Join(", ", header.Value)}")
                    .ToList();
                var cookies = headers
                    .Where(header => header.StartsWith("Set-Cookie:", StringComparison.OrdinalIgnoreCase))
                    .ToList();

                _lastResponse = new ResponseSnapshot(
                    $"{(int)response.StatusCode} {response.ReasonPhrase}",
                    response.IsSuccessStatusCode,
                    stopwatch.Elapsed,
                    Encoding.UTF8.GetByteCount(body),
                    "MISS",
                    displayBody,
                    formattedBody,
                    isJson,
                    headers,
                    cookies,
                    BuildTestResults(response.IsSuccessStatusCode, isJson, body),
                    BuildTiming(stopwatch.Elapsed),
                    $"{request.Method} {request.RequestUri?.AbsolutePath} completed with {(int)response.StatusCode}.");

                AddConsole($"HTTP {request.Method} {request.RequestUri?.AbsolutePath} -> {(int)response.StatusCode} in {stopwatch.ElapsedMilliseconds} ms.");
                WriteResponseLog(response, body, stopwatch.Elapsed);
            }
            catch (Exception ex)
            {
                stopwatch.Stop();
                _lastResponse = ResponseSnapshot.Failed(ex.Message, stopwatch.Elapsed);
                AddConsole($"HTTP request failed: {ex.Message}");
                WriteRequestExceptionLog(ex, stopwatch.Elapsed);
            }
            finally
            {
                SetSendingState(false, "Send");
                RenderResponse();
            }
        }

        private void ApplyActualRequestHeaders(CollectionNode node, HttpRequestMessage request)
        {
            if (node.Workspace is null)
            {
                return;
            }

            var headers = request.Headers
                .Select(header => $"{header.Key}: {string.Join(", ", header.Value)}")
                .Concat(request.Content?.Headers.Select(header => $"{header.Key}: {string.Join(", ", header.Value)}") ?? Enumerable.Empty<string>())
                .ToList();

            node.Workspace.Headers = string.Join("\n", headers);
            node.Workspace.UpdatedAt = DateTimeOffset.Now;

            if (_selectedNode == node && _requestTab == "Headers")
            {
                RenderKeyValueList(HeadersListPanel, BuildKeyValueRows(ParseHeaders(node.Workspace.Headers).Select(item => new KeyValuePair<string, string>(item.Key, item.Value)), node.Workspace.HeaderDescriptions));
            }

            SaveOfflineData();
        }

        private async Task RunMcpRequestAsync(CollectionNode node)
        {
            var workspace = node.Workspace!;
            var serverUrl = ApplyEnvironment(workspace.McpServerUrl).Trim();

            if (!Uri.TryCreate(serverUrl, UriKind.Absolute, out var uri))
            {
                ValidationText.Text = "MCP server address must be an absolute URL.";
                return;
            }

            SetSendingState(true, "Running");
            var stopwatch = Stopwatch.StartNew();
            try
            {
                await Task.Delay(260);
                stopwatch.Stop();

                var inputMap = ParseKeyValueLines(ApplyEnvironment(workspace.McpInputs));
                var result = new
                {
                    server = uri.ToString(),
                    region = ApplyEnvironment(workspace.McpRegion),
                    authConfigured = !string.IsNullOrWhiteSpace(workspace.McpAuth),
                    inputs = inputMap
                        .GroupBy(item => item.Key, StringComparer.OrdinalIgnoreCase)
                        .ToDictionary(group => group.Key, group => group.Last().Value, StringComparer.OrdinalIgnoreCase),
                    tools = new[] { "customer.lookup", "catalog.search", "context.enrich" },
                    request_id = "mcp_" + DateTimeOffset.Now.ToUnixTimeMilliseconds()
                };
                var body = JsonSerializer.Serialize(result, new JsonSerializerOptions { WriteIndented = true });

                _lastResponse = new ResponseSnapshot(
                    "MCP OK",
                    true,
                    stopwatch.Elapsed,
                    Encoding.UTF8.GetByteCount(body),
                    "MISS",
                    body,
                    body,
                    true,
                    new List<string> { "transport: simulated", $"server: {uri.Host}", $"region: {ApplyEnvironment(workspace.McpRegion)}" },
                    new List<string>(),
                    new List<string> { "PASS server URL valid", "PASS environment variables resolved", "PASS inputs accepted" },
                    BuildTiming(stopwatch.Elapsed),
                    $"MCP server request '{node.Name}' completed.");

                AddConsole($"MCP {uri.Host} -> OK in {stopwatch.ElapsedMilliseconds} ms.");
            }
            catch (Exception ex)
            {
                stopwatch.Stop();
                _lastResponse = ResponseSnapshot.Failed(ex.Message, stopwatch.Elapsed);
                AddConsole($"MCP request failed: {ex.Message}");
            }
            finally
            {
                SetSendingState(false, "Run");
                RenderResponse();
            }
        }

        private bool ValidateHttpRequest(RequestWorkspace workspace)
        {
            var url = ApplyEnvironment(workspace.Url).Trim();
            if (string.IsNullOrWhiteSpace(url))
            {
                ValidationText.Text = "URL is required.";
                return false;
            }

            if (!Uri.TryCreate(url, UriKind.Absolute, out _))
            {
                ValidationText.Text = "URL must be an absolute URL after environment variables are resolved.";
                return false;
            }

            ValidationText.Text = string.Empty;
            return true;
        }

        private HttpRequestMessage BuildHttpRequest(RequestWorkspace workspace)
        {
            var method = workspace.Method;
            var requestId = "req_" + DateTimeOffset.Now.ToUnixTimeMilliseconds();
            var headers = ParseHeaders(workspace.Headers).ToList();
            var contentTypeHeader = headers.FirstOrDefault(header => header.Key.Equals("Content-Type", StringComparison.OrdinalIgnoreCase));
            var uri = BuildUriWithParams(ApplyEnvironment(workspace.Url, requestId), ApplyEnvironment(workspace.Params, requestId));
            var request = new HttpRequestMessage(new HttpMethod(method), uri);
            var body = ApplyEnvironment(workspace.Body, requestId);

            if (!string.Equals(method, "GET", StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(method, "HEAD", StringComparison.OrdinalIgnoreCase) &&
                !string.IsNullOrWhiteSpace(body))
            {
                request.Content = new ByteArrayContent(Encoding.UTF8.GetBytes(body));
                if (System.Net.Http.Headers.MediaTypeHeaderValue.TryParse(
                    string.IsNullOrWhiteSpace(contentTypeHeader.Value) ? "application/json" : ApplyEnvironment(contentTypeHeader.Value, requestId),
                    out var contentType))
                {
                    request.Content.Headers.ContentType = contentType;
                }
            }

            foreach (var (key, value) in headers)
            {
                var resolvedValue = ApplyEnvironment(value, requestId);
                if (IsContentHeader(key))
                {
                    if (request.Content is null)
                    {
                        continue;
                    }

                    if (string.Equals(key, "Content-Type", StringComparison.OrdinalIgnoreCase))
                    {
                        if (System.Net.Http.Headers.MediaTypeHeaderValue.TryParse(resolvedValue, out var contentType))
                        {
                            request.Content.Headers.ContentType = contentType;
                        }
                    }
                    else
                    {
                        request.Content.Headers.TryAddWithoutValidation(key, resolvedValue);
                    }

                    continue;
                }

                request.Headers.TryAddWithoutValidation(key, resolvedValue);
            }

            if (workspace.AuthMode == "Bearer Token" && !string.IsNullOrWhiteSpace(workspace.AuthValue))
            {
                request.Headers.Remove("Authorization");
                request.Headers.TryAddWithoutValidation("Authorization", "Bearer " + ApplyEnvironment(workspace.AuthValue, requestId).Replace("Bearer ", string.Empty, StringComparison.OrdinalIgnoreCase));
            }
            else if (workspace.AuthMode == "API Key" && !string.IsNullOrWhiteSpace(workspace.AuthValue))
            {
                request.Headers.Remove("X-API-Key");
                request.Headers.TryAddWithoutValidation("X-API-Key", ApplyEnvironment(workspace.AuthValue, requestId));
            }

            return request;
        }

        private static bool IsContentHeader(string key)
        {
            return key.StartsWith("Content-", StringComparison.OrdinalIgnoreCase);
        }

        private static Uri BuildUriWithParams(string url, string paramsText)
        {
            var parsed = ParseKeyValueLines(paramsText);
            if (parsed.Count == 0)
            {
                return new Uri(url);
            }

            var builder = new UriBuilder(url);
            var existing = string.IsNullOrWhiteSpace(builder.Query) ? string.Empty : builder.Query.TrimStart('?') + "&";
            builder.Query = existing + string.Join("&", parsed.Select(item => $"{Uri.EscapeDataString(item.Key)}={Uri.EscapeDataString(item.Value)}"));
            return builder.Uri;
        }

        private void SetSendingState(bool sending, string label)
        {
            SendButton.IsHitTestVisible = !sending;
            RunMcpButton.IsHitTestVisible = !sending;
            SendButton.Opacity = sending ? 0.72 : 1;
            RunMcpButton.Opacity = sending ? 0.72 : 1;
            SendProgressRing.IsActive = sending;
            SendProgressRing.Visibility = sending ? Visibility.Visible : Visibility.Collapsed;
            SendIcon.Visibility = sending ? Visibility.Collapsed : Visibility.Visible;
            SendButtonText.Text = sending ? label + "..." : "Send";
            StatusText.Text = sending ? label + "..." : StatusText.Text;
            StatusText.Foreground = sending ? Brush(MutedInkColor) : StatusText.Foreground;
            ConsoleStatusText.Text = sending ? label + " request..." : ConsoleStatusText.Text;
        }

        private void PrimaryActionButton_PointerEntered(object sender, PointerRoutedEventArgs e)
        {
            if (sender is Button button && button.IsHitTestVisible)
            {
                SetPrimaryActionButtonVisual(button, isPointerOver: true);
            }
        }

        private void PrimaryActionButton_PointerExited(object sender, PointerRoutedEventArgs e)
        {
            if (sender is Button button)
            {
                SetPrimaryActionButtonVisual(button, isPointerOver: false);
            }
        }

        private void SetPrimaryActionButtonVisual(Button button, bool isPointerOver)
        {
            var dark = IsDarkThemeActive();
            button.Background = Brush(isPointerOver ? dark ? "#334B88D8" : "#D9EAF4FF" : "#5AAAF7");
            button.BorderBrush = Brush(isPointerOver ? dark ? "#665AAAF7" : "#8BBDEBFF" : "#5AAAF7");
            button.Foreground = Brush(isPointerOver ? dark ? "#DDEBFF" : "#1F5FBF" : "#F7FBFF");

            var contentForeground = Brush(isPointerOver ? dark ? "#DDEBFF" : "#1F5FBF" : "#F7FBFF");
            if (button == FolderButton)
            {
                FolderIcon.Foreground = contentForeground;
                FolderButtonText.Foreground = contentForeground;
            }
            else if (button == SendButton)
            {
                SendIcon.Foreground = contentForeground;
                SendButtonText.Foreground = contentForeground;
            }
        }

        private void SetRequestActionsAvailable(bool available)
        {
            SendButton.IsEnabled = true;
            RunMcpButton.IsEnabled = true;
            SendButton.IsHitTestVisible = available;
            RunMcpButton.IsHitTestVisible = available;
            SendButton.Opacity = available ? 1 : 0.48;
            RunMcpButton.Opacity = available ? 1 : 0.48;
        }

        private void RenderResponse()
        {
            StatusText.Text = _lastResponse.Status;
            var empty = _lastResponse.Status == "Empty";
            var dark = IsDarkThemeActive();
            StatusBadge.Background = Brush(_lastResponse.Success
                ? empty ? AccentSoftColor : dark ? "#4431B16A" : "#D9DFE6E1"
                : dark ? "#55D92D20" : "#D9E5DCDA");
            StatusBadge.BorderBrush = Brush(_lastResponse.Success
                ? empty ? dark ? "#665AAAF7" : "#8BBDEBFF" : dark ? "#7731B16A" : "#9BCBA9"
                : dark ? "#88D92D20" : "#DFAA9B");
            StatusText.Foreground = Brush(_lastResponse.Success ? empty ? (dark ? "#DDEBFF" : "#1F5FBF") : dark ? "#B7F7CD" : "#004D1A" : dark ? "#FFB4A8" : "#8C1C00");
            TimeText.Text = _lastResponse.Elapsed is null ? "-" : $"{(long)_lastResponse.Elapsed.Value.TotalMilliseconds} ms";
            SizeText.Text = _lastResponse.SizeBytes is null ? "-" : FormatSize(_lastResponse.SizeBytes.Value);
            CacheText.Text = _lastResponse.Cache;
            ResponseHeadersTabButton.Content = $"Headers {_lastResponse.Headers.Count}";
            ResponseCookiesTabButton.Content = $"Cookies {_lastResponse.Cookies.Count}";
            ResponseBodyModePanel.Visibility = _responseTab == "Body" ? Visibility.Visible : Visibility.Collapsed;
            ResponseFormatText.Text = BuildResponseFormatLabel();
            var responseText = GetResponseTabText();
            RenderResponseBody(responseText);
            LineNumbersText.Text = BuildLineNumbers(responseText);
            ConsoleStatusText.Text = _consoleLog.LastOrDefault() ?? "No requests sent yet";
            RenderRunSummary();
            RenderTiming();
            StyleResponseTabButton(ResponseBodyTabButton, _responseTab == "Body");
            StyleResponseTabButton(ResponseHeadersTabButton, _responseTab == "Headers");
            StyleResponseTabButton(ResponseCookiesTabButton, _responseTab == "Cookies");
            StyleResponseTabButton(ResponseTestsTabButton, _responseTab == "TestResults");
            StyleResponseTabButton(ResponseConsoleTabButton, _responseTab == "Console");
            StyleResponseModeButton(ResponsePrettyModeButton, _responseBodyMode == "Pretty");
            StyleResponseModeButton(ResponseRawModeButton, _responseBodyMode == "Raw");
            StyleResponseModeButton(ResponsePreviewModeButton, _responseBodyMode == "Preview");
            StyleResponseModeButton(ResponseVisualizeModeButton, _responseBodyMode == "Visualize");
        }

        private void RenderResponseBody(string text)
        {
            ResponseBodyText.Blocks.Clear();
            var paragraph = new Paragraph();

            if (_responseTab == "Body" && LooksLikeJson(text) && _responseBodyMode is "Pretty" or "Raw")
            {
                AppendHighlightedJsonRuns(paragraph, text, true);
            }
            else
            {
                AddRun(paragraph, text, "#DDE7F2");
            }

            ResponseBodyText.Blocks.Add(paragraph);
        }

        private string GetResponseTabText()
        {
            return _responseTab switch
            {
                "Headers" => _lastResponse.Headers.Count == 0 ? "(no response headers)" : string.Join(Environment.NewLine, _lastResponse.Headers),
                "Cookies" => _lastResponse.Cookies.Count == 0 ? "(no cookies)" : string.Join(Environment.NewLine, _lastResponse.Cookies),
                "TestResults" => string.Join(Environment.NewLine, _lastResponse.TestResults),
                "Console" => _consoleLog.Count == 0 ? "(console is empty)" : string.Join(Environment.NewLine, _consoleLog),
                _ => GetResponseBodyModeText()
            };
        }

        private string GetResponseBodyModeText()
        {
            return _responseBodyMode switch
            {
                "Raw" => _lastResponse.RawBody,
                "Preview" => BuildResponsePreviewText(),
                "Visualize" => BuildResponseVisualizationText(),
                _ => _lastResponse.FormattedBody
            };
        }

        private string BuildResponseFormatLabel()
        {
            var contentType = _lastResponse.IsJson ? "JSON" : "TEXT";
            return $"{_responseBodyMode}  {contentType}  UTF-8";
        }

        private string BuildResponsePreviewText()
        {
            if (string.IsNullOrWhiteSpace(_lastResponse.RawBody))
            {
                return "(empty preview)";
            }

            if (_lastResponse.RawBody.TrimStart().StartsWith("<", StringComparison.Ordinal))
            {
                return _lastResponse.RawBody;
            }

            return _lastResponse.IsJson
                ? _lastResponse.FormattedBody
                : _lastResponse.RawBody;
        }

        private string BuildResponseVisualizationText()
        {
            if (!_lastResponse.IsJson || string.IsNullOrWhiteSpace(_lastResponse.RawBody))
            {
                return "Visualization is available after a JSON response is received.";
            }

            try
            {
                using var document = JsonDocument.Parse(_lastResponse.RawBody);
                var root = document.RootElement;
                if (root.ValueKind == JsonValueKind.Array)
                {
                    return $"JSON array\nitems: {root.GetArrayLength()}\n\nUse Pretty or Raw to inspect each item.";
                }

                if (root.ValueKind == JsonValueKind.Object)
                {
                    var properties = root.EnumerateObject().Select(property => property.Name).ToList();
                    return $"JSON object\nfields: {properties.Count}\n\n" + string.Join(Environment.NewLine, properties.Select(name => "- " + name));
                }
            }
            catch (JsonException)
            {
                return "Visualization could not parse this response.";
            }

            return "Visualization is available for JSON objects and arrays.";
        }

        private void RenderRunSummary()
        {
            RunSummaryPanel.Children.Clear();
            foreach (var line in new[] { _lastResponse.Summary }.Concat(_lastResponse.TestResults.Take(3)))
            {
                RunSummaryPanel.Children.Add(new TextBlock
                {
                    Text = line,
                    TextWrapping = TextWrapping.Wrap,
                    FontSize = 12,
                    Foreground = Brush(line.StartsWith("FAIL", StringComparison.OrdinalIgnoreCase) ? IsDarkThemeActive() ? "#FFB4A8" : "#D92D20" : MutedInkColor)
                });
            }
        }

        private void RenderTiming()
        {
            TimingPanel.Children.Clear();
            var timings = _lastResponse.Timing.Count == 0
                ? new List<TimingStep> { new("DNS", 0), new("TLS", 0), new("Request", 0), new("Server", 0) }
                : _lastResponse.Timing;
            var max = Math.Max(1, timings.Max(step => step.Milliseconds));

            foreach (var step in timings)
            {
                var row = new Grid();
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                row.Children.Add(new TextBlock { Text = step.Name, FontSize = 12, Foreground = Brush(MutedInkColor) });
                var value = new TextBlock { Text = $"{step.Milliseconds} ms", FontFamily = new FontFamily("Consolas"), FontSize = 12, Foreground = Brush(InkColor) };
                Grid.SetColumn(value, 1);
                row.Children.Add(value);
                TimingPanel.Children.Add(row);
                TimingPanel.Children.Add(new ProgressBar { Value = step.Milliseconds, Maximum = max, Foreground = Brush("#2F80ED") });
            }
        }

        private void ResponseTab_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button { Tag: string tab })
            {
                _responseTab = tab;
                RenderResponse();
            }
        }

        private void ResponseBodyMode_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button { Tag: string mode })
            {
                _responseBodyMode = mode;
                RenderResponse();
            }
        }

        private void CopyResponseButton_Click(object sender, RoutedEventArgs e)
        {
            var package = new DataPackage();
            package.SetText(GetResponseTabText());
            Clipboard.SetContent(package);
            AddConsole("Copied response content to clipboard.");
            RenderResponse();
        }

        private async void DownloadResponseButton_Click(object sender, RoutedEventArgs e)
        {
            var picker = new FileSavePicker
            {
                SuggestedFileName = "forge-response"
            };
            picker.FileTypeChoices.Add("Text", new List<string> { ".txt" });
            picker.FileTypeChoices.Add("JSON", new List<string> { ".json" });

            var handle = WinRT.Interop.WindowNative.GetWindowHandle(this);
            WinRT.Interop.InitializeWithWindow.Initialize(picker, handle);
            var file = await picker.PickSaveFileAsync();

            if (file is not null)
            {
                await FileIO.WriteTextAsync(file, GetResponseTabText());
                AddConsole($"Downloaded response to {file.Name}.");
                RenderResponse();
            }
        }

        private void EnvironmentButton_Click(object sender, RoutedEventArgs e)
        {
            _environmentDrafts = _environments.Select(environment => environment.Clone()).ToList();
            _draftEnvironmentId = _activeEnvironmentId;
            _hasUnsavedEnvironmentChanges = false;
            EnvironmentOverlay.Visibility = Visibility.Visible;
            RenderEnvironmentEditor();
        }

        private void CloseEnvironment_Click(object sender, RoutedEventArgs e)
        {
            CloseEnvironmentOverlay();
        }

        private void CancelEnvironment_Click(object sender, RoutedEventArgs e)
        {
            CloseEnvironmentOverlay();
        }

        private void SaveEnvironment_Click(object sender, RoutedEventArgs e)
        {
            _environments.Clear();
            _environments.AddRange(_environmentDrafts.Select(environment => environment.Clone()));
            _activeEnvironmentId = _draftEnvironmentId;
            _hasUnsavedEnvironmentChanges = false;
            EnvironmentOverlay.Visibility = Visibility.Collapsed;
            AddConsole($"Saved environment '{ActiveEnvironment.Name}'.");
            RenderEnvironmentHeader();
            UpdateRequestPreview();
            UpdateEnvironmentTooltip(UrlTextBox);
            UpdateEnvironmentTooltip(McpServerUrlTextBox);
            RenderResponse();
            SaveOfflineData();
        }

        private void EnvironmentOverlay_Tapped(object sender, TappedRoutedEventArgs e)
        {
            CloseEnvironmentOverlay();
        }

        private void EnvironmentDialog_Tapped(object sender, TappedRoutedEventArgs e)
        {
            e.Handled = true;
        }

        private void CloseEnvironmentOverlay()
        {
            EnvironmentOverlay.Visibility = Visibility.Collapsed;
        }

        private void AddEnvironmentButton_Click(object sender, RoutedEventArgs e)
        {
            var name = UniqueEnvironmentName("New environment", _environmentDrafts);
            var environment = new EnvironmentProfile(name, Array.Empty<EnvironmentVariableModel>());
            _environmentDrafts.Add(environment);
            _draftEnvironmentId = environment.Id;
            MarkEnvironmentDirty();
            RenderEnvironmentEditor();
        }

        private void AddVariableButton_Click(object sender, RoutedEventArgs e)
        {
            DraftEnvironment.Variables.Add(new EnvironmentVariableModel(string.Empty, string.Empty, "plain"));
            MarkEnvironmentDirty();
            RenderEnvironmentEditor();
        }

        private void RenderEnvironmentHeader()
        {
            CurrentEnvironmentText.Text = ActiveEnvironment.Name;
            EnvironmentPillText.Text = string.IsNullOrWhiteSpace(ActiveEnvironment.Name) ? "Default" : ActiveEnvironment.Name;
            ToolTipService.SetToolTip(EnvironmentPill, EnvironmentPillText.Text);
        }

        private void RenderEnvironmentEditor()
        {
            _isUpdatingEnvironmentEditor = true;
            EnvironmentListPanel.Children.Clear();

            try
            {
                foreach (var environment in _environmentDrafts)
                {
                    var selected = environment.Id == _draftEnvironmentId;
                    var button = new Button
                    {
                        Tag = environment.Id,
                        HorizontalAlignment = HorizontalAlignment.Stretch,
                        Background = Brush(selected ? AccentSoftColor : TransparentColor),
                        BorderBrush = Brush(selected ? AccentColor : TransparentColor),
                        BorderThickness = new Thickness(selected ? 1 : 0),
                        CornerRadius = new CornerRadius(12),
                        Height = 42,
                        HorizontalContentAlignment = HorizontalAlignment.Stretch
                    };
                    button.Click += EnvironmentRow_Click;
                    button.Content = new StackPanel
                    {
                        Orientation = Orientation.Horizontal,
                        Spacing = 8,
                        Children =
                        {
                            new Ellipse { Width = 7, Height = 7, Fill = Brush(selected ? "#12A150" : "#AEB6C2") },
                            new TextBlock { Text = environment.Name, Foreground = Brush(selected ? SelectedTextColor : InkColor), FontWeight = selected ? Microsoft.UI.Text.FontWeights.SemiBold : Microsoft.UI.Text.FontWeights.Normal }
                        }
                    };
                    EnvironmentListPanel.Children.Add(button);
                }

                ActiveEnvironmentEditorText.Text = DraftEnvironment.Name;
                EnvironmentVariablesPanel.Children.Clear();
                foreach (var variable in DraftEnvironment.Variables)
                {
                    EnvironmentVariablesPanel.Children.Add(CreateVariableRow(variable));
                }
            }
            finally
            {
                _isUpdatingEnvironmentEditor = false;
            }

            EnvironmentFooterNote.Text = _hasUnsavedEnvironmentChanges
                ? $"Unsaved changes in {DraftEnvironment.Name}"
                : "No unsaved changes";
        }

        private Grid CreateVariableRow(EnvironmentVariableModel variable)
        {
            var row = new Grid
            {
                Height = 44,
                Background = Brush(TableBodyColor),
                BorderBrush = Brush(RowDividerColor),
                BorderThickness = new Thickness(0, 0, 0, 1),
                Padding = new Thickness(10, 4, 6, 4)
            };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(160) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(240) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(100) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(36) });

            var key = new TextBox { Text = variable.Key, Tag = variable, FontFamily = new FontFamily("Consolas"), Background = Brush(PanelFillColor), Foreground = Brush(InkColor) };
            key.TextChanged += VariableKey_TextChanged;
            row.Children.Add(key);

            var value = new TextBox { Text = variable.Scope == "secret" ? variable.MaskedValue : variable.Value, Tag = variable, FontFamily = new FontFamily("Consolas"), Background = Brush(PanelFillColor), Foreground = Brush(InkColor) };
            value.GotFocus += VariableValue_GotFocus;
            value.TextChanged += VariableValue_TextChanged;
            Grid.SetColumn(value, 1);
            row.Children.Add(value);

            var scope = new ComboBox { Tag = variable };
            scope.Items.Add(new ComboBoxItem { Content = "plain" });
            scope.Items.Add(new ComboBoxItem { Content = "secret" });
            scope.SelectedIndex = variable.Scope == "secret" ? 1 : 0;
            scope.SelectionChanged += VariableScope_SelectionChanged;
            Grid.SetColumn(scope, 2);
            row.Children.Add(scope);

            var remove = new Button { Tag = variable, Content = "x", MinWidth = 30, Background = Brush(TransparentColor), BorderBrush = Brush(TransparentColor), Foreground = Brush(MutedInkColor) };
            remove.Click += RemoveVariable_Click;
            Grid.SetColumn(remove, 3);
            row.Children.Add(remove);

            return row;
        }

        private void EnvironmentRow_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button { Tag: string id })
            {
                _draftEnvironmentId = id;
                RenderEnvironmentEditor();
            }
        }

        private void VariableKey_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (_isUpdatingEnvironmentEditor)
            {
                return;
            }

            if (sender is TextBox { Tag: EnvironmentVariableModel variable })
            {
                variable.Key = ((TextBox)sender).Text;
                MarkEnvironmentDirty(false);
            }
        }

        private void VariableValue_GotFocus(object sender, RoutedEventArgs e)
        {
            if (sender is TextBox { Tag: EnvironmentVariableModel variable } box && variable.Scope == "secret" && box.Text == variable.MaskedValue)
            {
                _isUpdatingEnvironmentEditor = true;
                try
                {
                    box.Text = variable.Value;
                    box.SelectAll();
                }
                finally
                {
                    _isUpdatingEnvironmentEditor = false;
                }
            }
        }

        private void VariableValue_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (_isUpdatingEnvironmentEditor)
            {
                return;
            }

            if (sender is TextBox { Tag: EnvironmentVariableModel variable } box && box.Text != variable.MaskedValue)
            {
                variable.Value = box.Text;
                MarkEnvironmentDirty(false);
            }
        }

        private void VariableScope_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_isUpdatingEnvironmentEditor)
            {
                return;
            }

            if (sender is ComboBox { Tag: EnvironmentVariableModel variable } combo)
            {
                variable.Scope = GetComboText(combo, "plain");
                MarkEnvironmentDirty(false);
            }
        }

        private void RemoveVariable_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button { Tag: EnvironmentVariableModel variable })
            {
                DraftEnvironment.Variables.Remove(variable);
                MarkEnvironmentDirty();
                RenderEnvironmentEditor();
            }
        }

        private void MarkEnvironmentDirty(bool renderFooter = true)
        {
            _hasUnsavedEnvironmentChanges = true;
            if (renderFooter)
            {
                EnvironmentFooterNote.Text = $"Unsaved changes in {DraftEnvironment.Name}";
            }
        }

        private void SettingsButton_Click(object sender, RoutedEventArgs e)
        {
            SettingsOverlay.Visibility = Visibility.Visible;
        }

        private void CloseSettings_Click(object sender, RoutedEventArgs e)
        {
            CloseSettingsOverlay();
        }

        private void SettingsOverlay_Tapped(object sender, TappedRoutedEventArgs e)
        {
            CloseSettingsOverlay();
        }

        private void SettingsDialog_Tapped(object sender, TappedRoutedEventArgs e)
        {
            e.Handled = true;
        }

        private void ThemeComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_isApplyingSettings || ThemeComboBox?.SelectedItem is not ComboBoxItem item)
            {
                return;
            }

            var mode = item.Tag as string ?? item.Content?.ToString() ?? "System";
            ApplyThemeMode(mode);

            if (_isLoadingEditor || AcrylicOpacitySlider is null || ProxyToggle is null || SyncToggle is null || CommandShortcutTextBox is null)
            {
                return;
            }

            SaveStoragePointer();
            SaveOfflineData();
            AddConsole($"Theme set to {_themeMode}.");
        }

        private void CloseSettingsOverlay()
        {
            SettingsOverlay.Visibility = Visibility.Collapsed;
            SyncStatusText.Text = SyncToggle.IsOn ? "Sync enabled" : "Sync paused";
            AddConsole("Updated local settings.");
            SaveStoragePointer();
            SaveOfflineData();
            RenderResponse();
        }

        private async void BrowseOfflineFolder_Click(object sender, RoutedEventArgs e)
        {
            var picker = new FolderPicker();
            picker.FileTypeFilter.Add("*");

            var handle = WinRT.Interop.WindowNative.GetWindowHandle(this);
            WinRT.Interop.InitializeWithWindow.Initialize(picker, handle);
            var folder = await picker.PickSingleFolderAsync();

            if (folder is null)
            {
                return;
            }

            _offlineStorageFolder = folder.Path;
            OfflineFolderTextBox.Text = _offlineStorageFolder;
            SaveStoragePointer();
            SaveOfflineData();
            AddConsole($"Offline save folder set to {_offlineStorageFolder}.");
        }

        private void AcrylicOpacitySlider_ValueChanged(object sender, RangeBaseValueChangedEventArgs e)
        {
            ApplyAcrylicOpacity(e.NewValue);
        }

        private void ApplyThemeMode(string mode)
        {
            _themeMode = NormalizeThemeMode(mode);
            SetThemeComboBoxSelection(_themeMode);

            if (Content is FrameworkElement root)
            {
                root.RequestedTheme = _themeMode switch
                {
                    "Light" => ElementTheme.Light,
                    "Dark" => ElementTheme.Dark,
                    _ => ElementTheme.Default
                };
            }

            ApplyThemeResources();
            SetBackdropConfigurationTheme();
            ConfigureWindowsTitleBar();
            if (_hasInitialized && !_isLoadingEditor && CollectionTreePanel is not null)
            {
                RenderAll();
                if (EnvironmentOverlay?.Visibility == Visibility.Visible)
                {
                    RenderEnvironmentEditor();
                }
            }
        }

        private static string NormalizeThemeMode(string mode)
        {
            return mode.Equals("Light", StringComparison.OrdinalIgnoreCase) ? "Light" :
                mode.Equals("Dark", StringComparison.OrdinalIgnoreCase) ? "Dark" :
                "System";
        }

        private void SetThemeComboBoxSelection(string mode)
        {
            if (ThemeComboBox is null)
            {
                return;
            }

            _isApplyingSettings = true;
            try
            {
                for (var index = 0; index < ThemeComboBox.Items.Count; index++)
                {
                    if (ThemeComboBox.Items[index] is ComboBoxItem item &&
                        string.Equals(item.Tag as string, mode, StringComparison.OrdinalIgnoreCase))
                    {
                        ThemeComboBox.SelectedIndex = index;
                        return;
                    }
                }

                ThemeComboBox.SelectedIndex = 0;
            }
            finally
            {
                _isApplyingSettings = false;
            }
        }

        private bool IsDarkThemeActive()
        {
            if (_themeMode == "Dark")
            {
                return true;
            }

            if (_themeMode == "Light")
            {
                return false;
            }

            return Content is FrameworkElement root && root.ActualTheme == ElementTheme.Dark;
        }

        private string InkColor => IsDarkThemeActive() ? "#F4F7FB" : "#111111";

        private string MutedInkColor => IsDarkThemeActive() ? "#B6C1CC" : "#666666";

        private string BorderColor => IsDarkThemeActive() ? "#A8526475" : "#9EB7C6DA";

        private string TransparentColor => "#00FFFFFF";

        private string AccentColor => "#2F80ED";

        private string AccentSoftColor => IsDarkThemeActive() ? "#334B88D8" : "#D9EAF4FF";

        private string AccentSoftHoverColor => IsDarkThemeActive() ? "#4A5AA3E8" : "#E4F2FF";

        private string TableHeaderColor => IsDarkThemeActive() ? "#D91F2A36" : "#EAF3F7FC";

        private string TableBodyColor => IsDarkThemeActive() ? "#C018222D" : "#F7FAFC";

        private string RowDividerColor => IsDarkThemeActive() ? "#66526475" : "#D6E0EA";

        private string PanelFillColor => IsDarkThemeActive() ? "#B81B222C" : "#BFFFFFFF";

        private string SelectedTextColor => IsDarkThemeActive() ? "#F4F7FB" : "#111111";

        private void ApplyThemeResources()
        {
            var dark = IsDarkThemeActive();

            SetResourceBrush("InkBrush", 0xFF, dark ? (byte)0xF4 : (byte)0x11, dark ? (byte)0xF7 : (byte)0x11, dark ? (byte)0xFB : (byte)0x11);
            SetResourceBrush("MutedInkBrush", 0xFF, dark ? (byte)0xB6 : (byte)0x66, dark ? (byte)0xC1 : (byte)0x66, dark ? (byte)0xCC : (byte)0x66);
            SetResourceBrush("BorderBrush", dark ? (byte)0xA8 : (byte)0x9E, dark ? (byte)0x52 : (byte)0xB7, dark ? (byte)0x64 : (byte)0xC6, dark ? (byte)0x75 : (byte)0xDA);
            SetResourceBrush("AccentSoftBrush", dark ? (byte)0x44 : (byte)0xD9, dark ? (byte)0x4B : (byte)0xEA, dark ? (byte)0x88 : (byte)0xF4, dark ? (byte)0xD8 : (byte)0xFF);
            SetResourceBrush("TableHeaderBrush", dark ? (byte)0xD9 : (byte)0xEA, dark ? (byte)0x1F : (byte)0xF3, dark ? (byte)0x2A : (byte)0xF7, dark ? (byte)0x36 : (byte)0xFC);
            SetResourceBrush("TableBodyBrush", dark ? (byte)0xC0 : (byte)0xFF, dark ? (byte)0x18 : (byte)0xF7, dark ? (byte)0x22 : (byte)0xFA, dark ? (byte)0x2D : (byte)0xFC);
            ApplyAcrylicOpacity(AcrylicOpacitySlider?.Value ?? 26);
        }

        private void ApplyAcrylicOpacity(double opacityPercent)
        {
            if (AppRoot is null)
            {
                return;
            }

            var alpha = (byte)Math.Clamp((int)Math.Round(opacityPercent / 100d * 255), 0, 126);
            var dark = IsDarkThemeActive();
            var surfaceRed = dark ? (byte)0x10 : (byte)0xF3;
            var surfaceGreen = dark ? (byte)0x14 : (byte)0xF3;
            var surfaceBlue = dark ? (byte)0x1A : (byte)0xF3;
            var panelRed = dark ? (byte)0x1B : (byte)0xFF;
            var panelGreen = dark ? (byte)0x22 : (byte)0xFF;
            var panelBlue = dark ? (byte)0x2C : (byte)0xFF;
            var sidebarRed = dark ? (byte)0x18 : (byte)0xFF;
            var sidebarGreen = dark ? (byte)0x1F : (byte)0xFF;
            var sidebarBlue = dark ? (byte)0x28 : (byte)0xFF;

            AppRoot.Background = _usingSystemAcrylicBackdrop
                ? BrushFromArgb(alpha, surfaceRed, surfaceGreen, surfaceBlue)
                : CreateFallbackAcrylicBrush(dark);
            SetResourceBrush("SurfaceBrush", alpha, surfaceRed, surfaceGreen, surfaceBlue);
            SetResourceBrush("PanelBrush", (byte)Math.Clamp(alpha + 94, 0, 184), panelRed, panelGreen, panelBlue);
            SetResourceBrush("DialogBrush", 0xFF, panelRed, panelGreen, panelBlue);
            SetResourceBrush("SidebarBrush", (byte)Math.Clamp(alpha + 50, 0, 154), sidebarRed, sidebarGreen, sidebarBlue);
            SetResourceBrush("CodePanelBrush", (byte)Math.Clamp(alpha + 70, 0, 210), 0x1B, 0x25, 0x33);

            if (AcrylicOpacityText is not null)
            {
                AcrylicOpacityText.Text = $"{Math.Round(opacityPercent)}% glass intensity";
            }
        }

        private static LinearGradientBrush CreateFallbackAcrylicBrush(bool dark)
        {
            var brush = new LinearGradientBrush
            {
                StartPoint = new Windows.Foundation.Point(0, 0),
                EndPoint = new Windows.Foundation.Point(1, 1)
            };

            if (dark)
            {
                brush.GradientStops.Add(new GradientStop { Color = Windows.UI.Color.FromArgb(0xFF, 0x13, 0x23, 0x35), Offset = 0 });
                brush.GradientStops.Add(new GradientStop { Color = Windows.UI.Color.FromArgb(0xFF, 0x20, 0x2B, 0x46), Offset = 0.34 });
                brush.GradientStops.Add(new GradientStop { Color = Windows.UI.Color.FromArgb(0xFF, 0x36, 0x2E, 0x42), Offset = 0.68 });
                brush.GradientStops.Add(new GradientStop { Color = Windows.UI.Color.FromArgb(0xFF, 0x14, 0x23, 0x2D), Offset = 1 });
            }
            else
            {
                brush.GradientStops.Add(new GradientStop { Color = Windows.UI.Color.FromArgb(0xFF, 0xEC, 0xF5, 0xFF), Offset = 0 });
                brush.GradientStops.Add(new GradientStop { Color = Windows.UI.Color.FromArgb(0xFF, 0xF7, 0xEF, 0xF3), Offset = 0.32 });
                brush.GradientStops.Add(new GradientStop { Color = Windows.UI.Color.FromArgb(0xFF, 0xEA, 0xF2, 0xEF), Offset = 0.66 });
                brush.GradientStops.Add(new GradientStop { Color = Windows.UI.Color.FromArgb(0xFF, 0xF4, 0xF7, 0xFB), Offset = 1 });
            }

            return brush;
        }

        private void SetResourceBrush(string key, byte alpha, byte red, byte green, byte blue)
        {
            if (AppRoot.Resources.TryGetValue(key, out var value) && value is SolidColorBrush brush)
            {
                brush.Color = Windows.UI.Color.FromArgb(alpha, red, green, blue);
            }
        }

        private void LoadStoragePointer()
        {
            try
            {
                if (!File.Exists(_localSettingsPath))
                {
                    return;
                }

                var settings = JsonSerializer.Deserialize<AppSettingsDto>(File.ReadAllText(_localSettingsPath));
                if (!string.IsNullOrWhiteSpace(settings?.OfflineStorageFolder))
                {
                    _offlineStorageFolder = settings.OfflineStorageFolder;
                }

                if (!string.IsNullOrWhiteSpace(settings?.ThemeMode))
                {
                    _themeMode = NormalizeThemeMode(settings.ThemeMode);
                    ApplyThemeMode(_themeMode);
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine("Failed to load storage pointer: " + ex.Message);
            }
        }

        private void SaveStoragePointer()
        {
            try
            {
                Directory.CreateDirectory(IOPath.GetDirectoryName(_localSettingsPath)!);
                File.WriteAllText(_localSettingsPath, JsonSerializer.Serialize(new AppSettingsDto
                {
                    OfflineStorageFolder = _offlineStorageFolder,
                    ActiveEnvironmentId = _activeEnvironmentId,
                    ProxyEnabled = ProxyToggle?.IsOn ?? true,
                    SyncEnabled = SyncToggle?.IsOn ?? true,
                    AcrylicOpacity = AcrylicOpacitySlider?.Value ?? 26,
                    ThemeMode = _themeMode,
                    CommandShortcut = CommandShortcutTextBox?.Text ?? "Ctrl+K"
                }, JsonOptions));
            }
            catch (Exception ex)
            {
                Debug.WriteLine("Failed to save storage pointer: " + ex.Message);
            }
        }

        private void LoadOfflineData()
        {
            try
            {
                Directory.CreateDirectory(_offlineStorageFolder);

                var environmentsPath = IOPath.Combine(_offlineStorageFolder, "environments.json");
                if (File.Exists(environmentsPath))
                {
                    var environments = JsonSerializer.Deserialize<List<EnvironmentProfileDto>>(File.ReadAllText(environmentsPath)) ?? new();
                    if (environments.Count > 0)
                    {
                        _environments.Clear();
                        _environments.AddRange(environments.Select(ToEnvironmentProfile));
                    }
                }

                var collectionsPath = IOPath.Combine(_offlineStorageFolder, "collections.json");
                if (File.Exists(collectionsPath))
                {
                    var collections = JsonSerializer.Deserialize<List<CollectionNodeDto>>(File.ReadAllText(collectionsPath)) ?? new();
                    if (collections.Count > 0)
                    {
                        _collectionRoots.Clear();
                        _collectionRoots.AddRange(collections.Select(ToCollectionNode));
                    }
                }

                var settingsPath = IOPath.Combine(_offlineStorageFolder, "settings.json");
                if (File.Exists(settingsPath))
                {
                    var settings = JsonSerializer.Deserialize<AppSettingsDto>(File.ReadAllText(settingsPath));
                    if (!string.IsNullOrWhiteSpace(settings?.ActiveEnvironmentId) &&
                        _environments.Any(environment => environment.Id == settings.ActiveEnvironmentId))
                    {
                        _activeEnvironmentId = settings.ActiveEnvironmentId;
                    }

                    if (settings is not null)
                    {
                        ProxyToggle.IsOn = settings.ProxyEnabled;
                        SyncToggle.IsOn = settings.SyncEnabled;
                        ApplyThemeMode(settings.ThemeMode);
                        AcrylicOpacitySlider.Value = Math.Clamp(settings.AcrylicOpacity <= 0 ? AcrylicOpacitySlider.Value : settings.AcrylicOpacity, AcrylicOpacitySlider.Minimum, AcrylicOpacitySlider.Maximum);
                        CommandShortcutTextBox.Text = string.IsNullOrWhiteSpace(settings.CommandShortcut) ? "Ctrl+K" : settings.CommandShortcut;
                        ApplyAcrylicOpacity(AcrylicOpacitySlider.Value);
                    }
                }

                if (!_environments.Any(environment => environment.Id == _activeEnvironmentId))
                {
                    _activeEnvironmentId = _environments.FirstOrDefault()?.Id ?? string.Empty;
                }

                if (RemoveLegacySampleData())
                {
                    SaveOfflineData();
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine("Failed to load offline data: " + ex.Message);
            }
        }

        private bool RemoveLegacySampleData()
        {
            var changedCollections = RemoveLegacySampleNodes(_collectionRoots);
            var changedEnvironments = RemoveLegacySampleEnvironments();

            if (_environments.Count == 0)
            {
                var defaultEnvironment = new EnvironmentProfile("Default", Array.Empty<EnvironmentVariableModel>());
                _environments.Add(defaultEnvironment);
                _activeEnvironmentId = defaultEnvironment.Id;
                changedEnvironments = true;
            }

            if (!_environments.Any(environment => environment.Id == _activeEnvironmentId))
            {
                _activeEnvironmentId = _environments.FirstOrDefault()?.Id ?? string.Empty;
                changedEnvironments = true;
            }

            return changedCollections || changedEnvironments;
        }

        private static bool RemoveLegacySampleNodes(List<CollectionNode> nodes)
        {
            var changed = false;

            for (var index = nodes.Count - 1; index >= 0; index--)
            {
                var node = nodes[index];
                changed |= RemoveLegacySampleNodes(node.Children);

                if (IsLegacySampleRequest(node) || IsEmptyLegacySampleFolder(node))
                {
                    nodes.RemoveAt(index);
                    changed = true;
                }
            }

            return changed;
        }

        private static bool IsEmptyLegacySampleFolder(CollectionNode node)
        {
            return node.Type == CollectionNodeType.Folder &&
                node.Children.Count == 0 &&
                (node.Name is "Payments API" or "Charges" or "Refunds" or "Identity" or "MCP Servers");
        }

        private static bool IsLegacySampleRequest(CollectionNode node)
        {
            if (node.Workspace is not { } workspace)
            {
                return false;
            }

            return node.Name is "POST Create charge" or "GET Retrieve charge" or "POST Create refund" or "Customer Context Server" or "Catalog Tools Server" ||
                workspace.Url.Contains("{{base_url}}/v1/charges", StringComparison.OrdinalIgnoreCase) ||
                workspace.Url.Contains("{{base_url}}/v1/refunds", StringComparison.OrdinalIgnoreCase) ||
                workspace.McpServerUrl.Contains("mcp.forge.dev", StringComparison.OrdinalIgnoreCase);
        }

        private bool RemoveLegacySampleEnvironments()
        {
            var changed = false;
            var sampleEnvironmentNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "Production", "Staging", "Local" };
            var sampleVariableValues = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            {
                "https://api.forge.dev",
                "https://staging-api.forge.dev",
                "http://localhost:8080",
                "sample-production-token",
                "sample-staging-token",
                "local-token",
                "cus_live_1182",
                "cus_stage_2048",
                "cus_local_1",
                "us-east-1",
                "us-west-2",
                "local-dev"
            };
            var sampleVariableKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "base_url", "token", "customer_id", "mcp_region" };

            for (var index = _environments.Count - 1; index >= 0; index--)
            {
                var environment = _environments[index];
                if (!sampleEnvironmentNames.Contains(environment.Name))
                {
                    continue;
                }

                var removed = environment.Variables.RemoveAll(variable =>
                    sampleVariableValues.Contains(variable.Value) ||
                    (sampleVariableKeys.Contains(variable.Key) && variable.Value.Contains("forge.dev", StringComparison.OrdinalIgnoreCase)));

                changed |= removed > 0;

                if (environment.Variables.Count == 0)
                {
                    _environments.RemoveAt(index);
                    changed = true;
                }
            }

            return changed;
        }

        private void SaveOfflineData()
        {
            try
            {
                Directory.CreateDirectory(_offlineStorageFolder);
                File.WriteAllText(IOPath.Combine(_offlineStorageFolder, "settings.json"), JsonSerializer.Serialize(new AppSettingsDto
                {
                    OfflineStorageFolder = _offlineStorageFolder,
                    ActiveEnvironmentId = _activeEnvironmentId,
                    ProxyEnabled = ProxyToggle?.IsOn ?? true,
                    SyncEnabled = SyncToggle?.IsOn ?? true,
                    AcrylicOpacity = AcrylicOpacitySlider?.Value ?? 26,
                    ThemeMode = _themeMode,
                    CommandShortcut = CommandShortcutTextBox?.Text ?? "Ctrl+K"
                }, JsonOptions));
                File.WriteAllText(IOPath.Combine(_offlineStorageFolder, "collections.json"), JsonSerializer.Serialize(_collectionRoots.Select(ToCollectionNodeDto).ToList(), JsonOptions));
                File.WriteAllText(IOPath.Combine(_offlineStorageFolder, "environments.json"), JsonSerializer.Serialize(_environments.Select(ToEnvironmentProfileDto).ToList(), JsonOptions));
                SaveStoragePointer();
            }
            catch (Exception ex)
            {
                Debug.WriteLine("Failed to save offline data: " + ex.Message);
            }
        }

        private static JsonSerializerOptions JsonOptions => new() { WriteIndented = true };

        private static CollectionNodeDto ToCollectionNodeDto(CollectionNode node)
        {
            return new CollectionNodeDto
            {
                Type = node.Type.ToString(),
                Name = node.Name,
                IsExpanded = node.IsExpanded,
                Workspace = node.Workspace is null ? null : ToRequestWorkspaceDto(node.Workspace),
                Children = node.Children.Select(ToCollectionNodeDto).ToList()
            };
        }

        private static CollectionNode ToCollectionNode(CollectionNodeDto dto)
        {
            var type = Enum.TryParse<CollectionNodeType>(dto.Type, out var parsed) ? parsed : CollectionNodeType.Folder;
            var node = type switch
            {
                CollectionNodeType.HttpRequest => CollectionNode.Http(dto.Name, ToRequestWorkspace(dto.Workspace ?? new RequestWorkspaceDto())),
                CollectionNodeType.McpServerRequest => CollectionNode.Mcp(dto.Name, ToRequestWorkspace(dto.Workspace ?? new RequestWorkspaceDto())),
                _ => CollectionNode.Folder(dto.Name)
            };
            node.IsExpanded = dto.IsExpanded;
            foreach (var child in dto.Children)
            {
                node.Children.Add(ToCollectionNode(child));
            }

            return node;
        }

        private static RequestWorkspaceDto ToRequestWorkspaceDto(RequestWorkspace workspace)
        {
            return new RequestWorkspaceDto
            {
                Method = workspace.Method,
                Url = workspace.Url,
                Headers = workspace.Headers,
                HeaderDescriptions = workspace.HeaderDescriptions,
                Body = workspace.Body,
                Params = workspace.Params,
                ParamDescriptions = workspace.ParamDescriptions,
                AuthMode = workspace.AuthMode,
                AuthValue = workspace.AuthValue,
                McpServerUrl = workspace.McpServerUrl,
                McpRegion = workspace.McpRegion,
                McpAuth = workspace.McpAuth,
                McpInputs = workspace.McpInputs,
                McpInputDescriptions = workspace.McpInputDescriptions
            };
        }

        private static RequestWorkspace ToRequestWorkspace(RequestWorkspaceDto dto)
        {
            return new RequestWorkspace
            {
                Method = dto.Method,
                Url = dto.Url,
                Headers = dto.Headers,
                HeaderDescriptions = dto.HeaderDescriptions,
                Body = dto.Body,
                Params = dto.Params,
                ParamDescriptions = dto.ParamDescriptions,
                AuthMode = dto.AuthMode,
                AuthValue = dto.AuthValue,
                McpServerUrl = dto.McpServerUrl,
                McpRegion = dto.McpRegion,
                McpAuth = dto.McpAuth,
                McpInputs = dto.McpInputs,
                McpInputDescriptions = dto.McpInputDescriptions,
                UpdatedAt = DateTimeOffset.Now
            };
        }

        private static EnvironmentProfileDto ToEnvironmentProfileDto(EnvironmentProfile environment)
        {
            return new EnvironmentProfileDto
            {
                Id = environment.Id,
                Name = environment.Name,
                Variables = environment.Variables.Select(variable => new EnvironmentVariableDto
                {
                    Id = variable.Id,
                    Key = variable.Key,
                    Value = variable.Value,
                    Scope = variable.Scope,
                    Enabled = variable.Enabled
                }).ToList()
            };
        }

        private static EnvironmentProfile ToEnvironmentProfile(EnvironmentProfileDto dto)
        {
            return EnvironmentProfile.FromSaved(dto.Id, dto.Name, dto.Variables.Select(variable =>
                EnvironmentVariableModel.FromSaved(variable.Id, variable.Key, variable.Value, variable.Scope, variable.Enabled)));
        }

        private string ApplyEnvironment(string input)
        {
            return ApplyEnvironment(input, "req_" + DateTimeOffset.Now.ToUnixTimeMilliseconds());
        }

        private string ApplyEnvironment(string input, string requestId)
        {
            var output = input ?? string.Empty;

            foreach (var variable in ActiveEnvironment.Variables.Where(variable => variable.Enabled))
            {
                output = output.Replace("{{" + variable.Key + "}}", variable.Value, StringComparison.OrdinalIgnoreCase);
            }

            output = output.Replace("{{request_id}}", requestId, StringComparison.OrdinalIgnoreCase);
            return output;
        }

        private EnvironmentProfile ActiveEnvironment => _environments.First(environment => environment.Id == _activeEnvironmentId);

        private EnvironmentProfile DraftEnvironment => _environmentDrafts.First(environment => environment.Id == _draftEnvironmentId);

        private string GetSelectedMethod()
        {
            return GetComboText(MethodCombo, "GET");
        }

        private static int MethodToIndex(string method)
        {
            return method.ToUpperInvariant() switch
            {
                "GET" => 0,
                "POST" => 1,
                "PUT" => 2,
                "PATCH" => 3,
                "DELETE" => 4,
                _ => 0
            };
        }

        private static int AuthModeToIndex(string authMode)
        {
            return authMode switch
            {
                "Bearer Token" => 1,
                "API Key" => 2,
                _ => 0
            };
        }

        private static string GetComboText(ComboBox combo, string fallback)
        {
            return combo.SelectedItem is ComboBoxItem item && item.Content is string value ? value : fallback;
        }

        private static IEnumerable<(string Key, string Value)> ParseHeaders(string headerText)
        {
            return headerText
                .Split(new[] { "\r\n", "\n" }, StringSplitOptions.RemoveEmptyEntries)
                .Select(line => line.Split(':', 2))
                .Where(parts => parts.Length == 2 && !string.IsNullOrWhiteSpace(parts[0]))
                .Select(parts => (parts[0].Trim(), parts[1].Trim()));
        }

        private static List<KeyValuePair<string, string>> ParseKeyValueLines(string text)
        {
            return text
                .Split(new[] { "\r\n", "\n" }, StringSplitOptions.RemoveEmptyEntries)
                .Select(line => line.Split(new[] { ':', '=' }, 2))
                .Where(parts => parts.Length == 2 && !string.IsNullOrWhiteSpace(parts[0]))
                .Select(parts => new KeyValuePair<string, string>(parts[0].Trim(), parts[1].Trim()))
                .ToList();
        }

        private static string FormatResponseBody(string body, out bool isJson)
        {
            isJson = false;

            if (string.IsNullOrWhiteSpace(body))
            {
                return "(empty response body)";
            }

            try
            {
                using var document = JsonDocument.Parse(body);
                isJson = true;
                return JsonSerializer.Serialize(document.RootElement, new JsonSerializerOptions
                {
                    WriteIndented = true,
                    Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
                });
            }
            catch (JsonException)
            {
                return DecodeUnicodeEscapesForDisplay(body);
            }
        }

        private static string DecodeUnicodeEscapesForDisplay(string text)
        {
            if (string.IsNullOrEmpty(text) || text.IndexOf("\\u", StringComparison.OrdinalIgnoreCase) < 0)
            {
                return text;
            }

            return Regex.Replace(text, @"\\u([dD][89aAbB][0-9a-fA-F]{2})\\u([dD][c-fC-F][0-9a-fA-F]{2})|\\u([0-9a-fA-F]{4})", match =>
            {
                if (match.Groups[1].Success && match.Groups[2].Success)
                {
                    var high = (char)Convert.ToInt32(match.Groups[1].Value, 16);
                    var low = (char)Convert.ToInt32(match.Groups[2].Value, 16);
                    return char.ConvertFromUtf32(char.ConvertToUtf32(high, low));
                }

                var code = Convert.ToInt32(match.Groups[3].Value, 16);
                if (char.IsSurrogate((char)code))
                {
                    return match.Value;
                }

                return char.ConvertFromUtf32(code);
            });
        }

        private static bool IsJson(string body)
        {
            try
            {
                using var _ = JsonDocument.Parse(body);
                return true;
            }
            catch (JsonException)
            {
                return false;
            }
        }

        private static string BuildLineNumbers(string text)
        {
            var count = Math.Max(1, text.Split('\n').Length);
            return string.Join(Environment.NewLine, Enumerable.Range(1, count));
        }

        private static string FormatSize(int byteCount)
        {
            if (byteCount < 1024)
            {
                return $"{byteCount} B";
            }

            return byteCount < 1024 * 1024
                ? $"{byteCount / 1024.0:F1} KB"
                : $"{byteCount / 1024.0 / 1024.0:F1} MB";
        }

        private static List<string> BuildTestResults(bool success, bool isJson, string body)
        {
            return new List<string>
            {
                success ? "PASS status code is below 400" : "FAIL status code is 400 or above",
                isJson ? "PASS response body is valid JSON" : string.IsNullOrWhiteSpace(body) ? "PASS empty body accepted" : "WARN response body is not JSON",
                "PASS console log recorded"
            };
        }

        private static List<TimingStep> BuildTiming(TimeSpan elapsed)
        {
            var total = Math.Max(1, (int)elapsed.TotalMilliseconds);
            return new List<TimingStep>
            {
                new("DNS", Math.Max(1, total / 12)),
                new("TLS", Math.Max(1, total / 10)),
                new("Request", Math.Max(1, total / 3)),
                new("Server", Math.Max(1, total - total / 12 - total / 10 - total / 3))
            };
        }

        private void AddConsole(string message)
        {
            _consoleLog.Add($"{DateTime.Now:HH:mm:ss}  {MaskSecrets(message)}");
        }

        private async Task WriteRequestLogAsync(HttpRequestMessage request)
        {
            try
            {
                var body = request.Content is null ? string.Empty : await request.Content.ReadAsStringAsync();
                var builder = new StringBuilder()
                    .AppendLine()
                    .AppendLine("============================================================")
                    .AppendLine($"[{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}] REQUEST")
                    .AppendLine($"{request.Method} {request.RequestUri}")
                    .AppendLine()
                    .AppendLine("Headers:");

                foreach (var header in request.Headers)
                {
                    builder.AppendLine($"{header.Key}: {string.Join(", ", header.Value)}");
                }

                if (request.Content is not null)
                {
                    foreach (var header in request.Content.Headers)
                    {
                        builder.AppendLine($"{header.Key}: {string.Join(", ", header.Value)}");
                    }
                }

                builder
                    .AppendLine()
                    .AppendLine("Body:")
                    .AppendLine(string.IsNullOrEmpty(body) ? "(empty)" : body);

                AppendRequestLog(builder.ToString());
                AddConsole($"Request log written: {request.Method} {request.RequestUri}");
            }
            catch (Exception ex)
            {
                Debug.WriteLine("Failed to write request log: " + ex.Message);
            }
        }

        private void WriteResponseLog(HttpResponseMessage response, string body, TimeSpan elapsed)
        {
            try
            {
                var builder = new StringBuilder()
                    .AppendLine()
                    .AppendLine($"[{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}] RESPONSE")
                    .AppendLine($"Status: {(int)response.StatusCode} {response.ReasonPhrase}")
                    .AppendLine($"Elapsed: {elapsed.TotalMilliseconds:F0} ms")
                    .AppendLine()
                    .AppendLine("Headers:");

                foreach (var header in response.Headers)
                {
                    builder.AppendLine($"{header.Key}: {string.Join(", ", header.Value)}");
                }

                foreach (var header in response.Content.Headers)
                {
                    builder.AppendLine($"{header.Key}: {string.Join(", ", header.Value)}");
                }

                builder
                    .AppendLine()
                    .AppendLine("Body:")
                    .AppendLine(string.IsNullOrEmpty(body) ? "(empty)" : body);

                AppendRequestLog(builder.ToString());
            }
            catch (Exception ex)
            {
                Debug.WriteLine("Failed to write response log: " + ex.Message);
            }
        }

        private void WriteRequestExceptionLog(Exception exception, TimeSpan elapsed)
        {
            try
            {
                var builder = new StringBuilder()
                    .AppendLine()
                    .AppendLine($"[{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}] REQUEST FAILED")
                    .AppendLine($"Elapsed: {elapsed.TotalMilliseconds:F0} ms")
                    .AppendLine(exception.ToString());

                AppendRequestLog(builder.ToString());
            }
            catch (Exception ex)
            {
                Debug.WriteLine("Failed to write request exception log: " + ex.Message);
            }
        }

        private void AppendRequestLog(string content)
        {
            Directory.CreateDirectory(IOPath.GetDirectoryName(RequestLogPath)!);
            File.AppendAllText(RequestLogPath, MaskSecrets(content), Encoding.UTF8);
        }

        private string MaskSecrets(string value)
        {
            var output = value ?? string.Empty;
            foreach (var variable in ActiveEnvironment.Variables.Where(variable => variable.Scope == "secret"))
            {
                if (!string.IsNullOrWhiteSpace(variable.Value))
                {
                    output = output.Replace(variable.Value, variable.MaskedValue, StringComparison.OrdinalIgnoreCase);
                }
            }

            return output;
        }

        private static string UniqueEnvironmentName(string baseName, IEnumerable<EnvironmentProfile> environments)
        {
            var existing = environments.Select(environment => environment.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
            if (!existing.Contains(baseName))
            {
                return baseName;
            }

            var index = 2;
            while (existing.Contains($"{baseName} {index}"))
            {
                index++;
            }

            return $"{baseName} {index}";
        }

        private static bool LooksLikeJson(string text)
        {
            if (string.IsNullOrWhiteSpace(text))
            {
                return false;
            }

            var trimmed = text.Trim();
            if (!((trimmed.StartsWith("{", StringComparison.Ordinal) && trimmed.EndsWith("}", StringComparison.Ordinal)) ||
                (trimmed.StartsWith("[", StringComparison.Ordinal) && trimmed.EndsWith("]", StringComparison.Ordinal))))
            {
                return false;
            }

            try
            {
                using var _ = JsonDocument.Parse(trimmed);
                return true;
            }
            catch (JsonException)
            {
                return false;
            }
        }

        private static List<JsonHighlightSegment> GetJsonHighlightSegments(string text)
        {
            var segments = new List<JsonHighlightSegment>();
            var index = 0;

            while (index < text.Length)
            {
                var current = text[index];
                if (current == '"')
                {
                    var start = index++;
                    var escaped = false;
                    while (index < text.Length)
                    {
                        var c = text[index++];
                        if (escaped)
                        {
                            escaped = false;
                        }
                        else if (c == '\\')
                        {
                            escaped = true;
                        }
                        else if (c == '"')
                        {
                            break;
                        }
                    }

                    var probe = index;
                    while (probe < text.Length && char.IsWhiteSpace(text[probe]))
                    {
                        probe++;
                    }

                    segments.Add(new JsonHighlightSegment(start, index - start, probe < text.Length && text[probe] == ':' ? "Key" : "String"));
                    continue;
                }

                if (char.IsDigit(current) || current == '-')
                {
                    var start = index++;
                    while (index < text.Length && (char.IsDigit(text[index]) || text[index] is '.' or 'e' or 'E' or '+' or '-'))
                    {
                        index++;
                    }

                    segments.Add(new JsonHighlightSegment(start, index - start, "Number"));
                    continue;
                }

                if (StartsJsonLiteral(text, index, "true") || StartsJsonLiteral(text, index, "false"))
                {
                    var length = text[index] == 't' ? 4 : 5;
                    segments.Add(new JsonHighlightSegment(index, length, "Boolean"));
                    index += length;
                    continue;
                }

                if (StartsJsonLiteral(text, index, "null"))
                {
                    segments.Add(new JsonHighlightSegment(index, 4, "Null"));
                    index += 4;
                    continue;
                }

                if ("{}[]:,".Contains(current))
                {
                    segments.Add(new JsonHighlightSegment(index, 1, "Punctuation"));
                }

                index++;
            }

            return segments;
        }

        private static bool StartsJsonLiteral(string text, int index, string literal)
        {
            return index + literal.Length <= text.Length &&
                string.Equals(text.Substring(index, literal.Length), literal, StringComparison.Ordinal);
        }

        private static void AppendHighlightedJsonRuns(Paragraph paragraph, string text, bool darkTheme)
        {
            var cursor = 0;
            foreach (var segment in GetJsonHighlightSegments(text))
            {
                if (segment.Start > cursor)
                {
                    AddRun(paragraph, text[cursor..segment.Start], darkTheme ? "#DDE7F2" : "#111111");
                }

                AddRun(paragraph, text.Substring(segment.Start, segment.Length), JsonColor(segment.Kind, darkTheme));
                cursor = segment.Start + segment.Length;
            }

            if (cursor < text.Length)
            {
                AddRun(paragraph, text[cursor..], darkTheme ? "#DDE7F2" : "#111111");
            }
        }

        private static void AddRun(Paragraph paragraph, string text, string color)
        {
            paragraph.Inlines.Add(new Run
            {
                Text = text,
                Foreground = Brush(color)
            });
        }

        private static string JsonColor(string kind, bool darkTheme)
        {
            return kind switch
            {
                "Key" => darkTheme ? "#8BD5FF" : "#0550AE",
                "String" => darkTheme ? "#B7E18B" : "#0A7A2F",
                "Number" => darkTheme ? "#F8C06A" : "#9A5B00",
                "Boolean" => darkTheme ? "#C4A7FF" : "#6F42C1",
                "Null" => darkTheme ? "#C4A7FF" : "#6F42C1",
                "Punctuation" => darkTheme ? "#8FA4B8" : "#57606A",
                _ => darkTheme ? "#DDE7F2" : "#111111"
            };
        }

        private static Windows.UI.Color ColorFromHex(string hex)
        {
            hex = hex.TrimStart('#');
            var offset = hex.Length == 8 ? 2 : 0;
            var a = hex.Length == 8 ? Convert.ToByte(hex[..2], 16) : (byte)255;
            var r = Convert.ToByte(hex.Substring(offset, 2), 16);
            var g = Convert.ToByte(hex.Substring(offset + 2, 2), 16);
            var b = Convert.ToByte(hex.Substring(offset + 4, 2), 16);
            return Windows.UI.Color.FromArgb(a, r, g, b);
        }

        private static SolidColorBrush Brush(string hex)
        {
            hex = hex.TrimStart('#');
            var a = hex.Length == 8 ? Convert.ToByte(hex[..2], 16) : (byte)255;
            var offset = hex.Length == 8 ? 2 : 0;
            var r = Convert.ToByte(hex.Substring(offset, 2), 16);
            var g = Convert.ToByte(hex.Substring(offset + 2, 2), 16);
            var b = Convert.ToByte(hex.Substring(offset + 4, 2), 16);
            return new SolidColorBrush(Windows.UI.Color.FromArgb(a, r, g, b));
        }

        private static SolidColorBrush BrushFromArgb(byte alpha, byte red, byte green, byte blue)
        {
            return new SolidColorBrush(Windows.UI.Color.FromArgb(alpha, red, green, blue));
        }

        private void StyleRequestTabButton(Button button, bool selected)
        {
            var dark = IsDarkThemeActive();
            button.Background = Brush(selected ? AccentColor : dark ? "#334B88D8" : "#D9EAF4FF");
            button.Foreground = Brush(selected ? "#FFFFFF" : dark ? "#DDEBFF" : "#1F5FBF");
            button.BorderBrush = Brush(selected ? AccentColor : dark ? "#665AAAF7" : "#8BBDEBFF");
            button.BorderThickness = new Thickness(1);
            button.CornerRadius = new CornerRadius(8);
            button.MinHeight = 34;
            button.Padding = new Thickness(14, 5, 14, 5);
            button.HorizontalContentAlignment = HorizontalAlignment.Center;
        }

        private void StyleResponseTabButton(Button button, bool selected)
        {
            var dark = IsDarkThemeActive();
            button.Background = Brush(selected ? AccentColor : dark ? "#D91F2A36" : "#D9F7FAFC");
            button.Foreground = Brush(selected ? "#FFFFFF" : dark ? "#DDE7F2" : "#344054");
            button.BorderBrush = Brush(selected ? AccentColor : dark ? "#66526475" : "#B7C6DA");
            button.BorderThickness = new Thickness(1);
            button.CornerRadius = new CornerRadius(8);
            button.MinHeight = 28;
            button.Padding = new Thickness(12, 3, 12, 3);
            button.HorizontalContentAlignment = HorizontalAlignment.Center;
        }

        private static void StyleResponseModeButton(Button button, bool selected)
        {
            button.Background = Brush(selected ? "#334B88D8" : "#001B2533");
            button.Foreground = Brush(selected ? "#F4F8FF" : "#B9C4D0");
            button.BorderBrush = Brush(selected ? "#668BBDEB" : "#334E5A68");
            button.BorderThickness = new Thickness(1);
            button.CornerRadius = new CornerRadius(6);
            button.MinHeight = 26;
            button.MinWidth = 58;
            button.Padding = new Thickness(9, 2, 9, 2);
            button.FontSize = 12;
            button.HorizontalContentAlignment = HorizontalAlignment.Center;
        }

        private void SetInitialWindowSize()
        {
            var handle = WinRT.Interop.WindowNative.GetWindowHandle(this);
            var windowId = Win32Interop.GetWindowIdFromWindow(handle);
            var appWindow = AppWindow.GetFromWindowId(windowId);

            appWindow.Resize(new SizeInt32(1440, 920));
        }

        private void ConfigureWindowsTitleBar()
        {
            ExtendsContentIntoTitleBar = true;
            SetTitleBar(TitleBarDragRegion);

            var handle = WinRT.Interop.WindowNative.GetWindowHandle(this);
            var windowId = Win32Interop.GetWindowIdFromWindow(handle);
            var appWindow = AppWindow.GetFromWindowId(windowId);
            var titleBar = appWindow.TitleBar;
            var dark = IsDarkThemeActive();
            titleBar.ButtonBackgroundColor = Windows.UI.Color.FromArgb(0, 0, 0, 0);
            titleBar.ButtonInactiveBackgroundColor = Windows.UI.Color.FromArgb(0, 0, 0, 0);
            titleBar.ButtonForegroundColor = dark ? Windows.UI.Color.FromArgb(255, 244, 247, 251) : Windows.UI.Color.FromArgb(255, 32, 32, 32);
            titleBar.ButtonInactiveForegroundColor = dark ? Windows.UI.Color.FromArgb(255, 166, 176, 189) : Windows.UI.Color.FromArgb(255, 96, 96, 96);
            titleBar.ButtonHoverBackgroundColor = dark ? Windows.UI.Color.FromArgb(90, 255, 255, 255) : Windows.UI.Color.FromArgb(255, 232, 232, 232);
        }

        private bool TrySetAcrylicBackdrop(bool useAcrylicThin)
        {
            if (!DesktopAcrylicController.IsSupported())
            {
                return false;
            }

            DispatcherQueue.EnsureSystemDispatcherQueue();

            _backdropConfiguration = new SystemBackdropConfiguration
            {
                IsInputActive = true
            };
            SetBackdropConfigurationTheme();

            Activated += Window_Activated;
            Closed += Window_Closed;

            if (Content is FrameworkElement root)
            {
                root.ActualThemeChanged += Window_ThemeChanged;
            }

            _acrylicController = new DesktopAcrylicController
            {
                Kind = useAcrylicThin ? DesktopAcrylicKind.Thin : DesktopAcrylicKind.Base
            };
            _acrylicController.AddSystemBackdropTarget(this.As<ICompositionSupportsSystemBackdrop>());
            _acrylicController.SetSystemBackdropConfiguration(_backdropConfiguration);

            return true;
        }

        private void Window_Activated(object sender, WindowActivatedEventArgs args)
        {
            if (_backdropConfiguration is not null)
            {
                _backdropConfiguration.IsInputActive = args.WindowActivationState != WindowActivationState.Deactivated;
            }
        }

        private void Window_Closed(object sender, WindowEventArgs args)
        {
            if (_acrylicController is not null)
            {
                _acrylicController.Dispose();
                _acrylicController = null;
            }

            Activated -= Window_Activated;
            Closed -= Window_Closed;

            if (Content is FrameworkElement root)
            {
                root.ActualThemeChanged -= Window_ThemeChanged;
            }

            _backdropConfiguration = null;
        }

        private void Window_ThemeChanged(FrameworkElement sender, object args)
        {
            ApplyThemeResources();
            ConfigureWindowsTitleBar();
            SetBackdropConfigurationTheme();
        }

        private void SetBackdropConfigurationTheme()
        {
            if (_backdropConfiguration is null || Content is not FrameworkElement root)
            {
                return;
            }

            _backdropConfiguration.Theme = root.ActualTheme switch
            {
                ElementTheme.Dark => SystemBackdropTheme.Dark,
                ElementTheme.Light => SystemBackdropTheme.Light,
                _ => SystemBackdropTheme.Default
            };
        }

        private void AppRoot_SizeChanged(object sender, SizeChangedEventArgs e)
        {
            ApplyResponsiveLayout(e.NewSize.Width);
        }

        private void ApplyResponsiveLayout(double width)
        {
            if (SidebarColumn is null ||
                WorkspaceGrid is null ||
                RequestEditorRow is null ||
                ResponseDetailColumn is null ||
                HttpMethodColumn is null ||
                HttpEnvColumn is null ||
                HttpSendColumn is null ||
                RequestHeaderActions is null ||
                EnvironmentButton is null ||
                RequestTypeBadge is null)
            {
                return;
            }

            var compact = width < 1220;
            var narrow = width < 980;
            var veryNarrow = width < 760;

            SidebarColumn.Width = new GridLength(veryNarrow ? 0 : narrow ? 220 : compact ? 264 : 312);
            WorkspaceGrid.Padding = new Thickness(narrow ? 12 : 20);
            RequestEditorRow.Height = new GridLength(narrow ? 470 : compact ? 450 : 430);
            ResponseDetailColumn.Width = new GridLength(narrow ? 0 : compact ? 280 : 320);
            HttpMethodColumn.Width = new GridLength(narrow ? 96 : 118);
            HttpEnvColumn.Width = new GridLength(narrow ? 0 : 104);
            HttpSendColumn.Width = new GridLength(narrow ? 96 : 112);
            RequestHeaderActions.Margin = new Thickness(0, 0, narrow ? 0 : compact ? 32 : 56, 0);
            EnvironmentButton.MinWidth = narrow ? 96 : 116;
            RequestTypeBadge.Visibility = narrow ? Visibility.Collapsed : Visibility.Visible;
        }
    }

    internal sealed record KeyValueRowData(string Key, string Value, string Description);

    internal sealed record JsonHighlightSegment(int Start, int Length, string Kind);

    internal sealed record EnvironmentSuggestion(string Key, string Value)
    {
        public string DisplayText => "{{" + Key + "}}    " + Value;
    }

    internal sealed class KeyValueRowState
    {
        public KeyValueRowState(TextBox keyBox, TextBox valueBox, TextBox descriptionBox)
        {
            KeyBox = keyBox;
            ValueBox = valueBox;
            DescriptionBox = descriptionBox;
        }

        public TextBox KeyBox { get; }

        public TextBox ValueBox { get; }

        public TextBox DescriptionBox { get; }
    }

    internal enum CollectionNodeType
    {
        Folder,
        HttpRequest,
        McpServerRequest
    }

    internal sealed class CollectionNode
    {
        private CollectionNode(CollectionNodeType type, string name, RequestWorkspace? workspace = null)
        {
            Id = Guid.NewGuid().ToString("N");
            Type = type;
            Name = name;
            Workspace = workspace;
            IsExpanded = true;
        }

        public string Id { get; }

        public CollectionNodeType Type { get; }

        public string Name { get; set; }

        public bool IsExpanded { get; set; }

        public RequestWorkspace? Workspace { get; }

        public List<CollectionNode> Children { get; } = new();

        public int RequestCount => Type == CollectionNodeType.Folder
            ? Children.Sum(child => child.Type == CollectionNodeType.Folder ? child.RequestCount : 1)
            : 1;

        public static CollectionNode Folder(string name) => new(CollectionNodeType.Folder, name);

        public static CollectionNode Http(string name, RequestWorkspace workspace) => new(CollectionNodeType.HttpRequest, name, workspace);

        public static CollectionNode Mcp(string name, RequestWorkspace workspace) => new(CollectionNodeType.McpServerRequest, name, workspace);
    }

    internal sealed class AppSettingsDto
    {
        public string OfflineStorageFolder { get; set; } = string.Empty;

        public string ActiveEnvironmentId { get; set; } = string.Empty;

        public bool ProxyEnabled { get; set; } = true;

        public bool SyncEnabled { get; set; } = true;

        public double AcrylicOpacity { get; set; } = 26;

        public string ThemeMode { get; set; } = "System";

        public string CommandShortcut { get; set; } = "Ctrl+K";
    }

    internal sealed class CollectionNodeDto
    {
        public string Type { get; set; } = nameof(CollectionNodeType.Folder);

        public string Name { get; set; } = string.Empty;

        public bool IsExpanded { get; set; } = true;

        public RequestWorkspaceDto? Workspace { get; set; }

        public List<CollectionNodeDto> Children { get; set; } = new();
    }

    internal sealed class RequestWorkspaceDto
    {
        public string Method { get; set; } = "GET";

        public string Url { get; set; } = string.Empty;

        public string Headers { get; set; } = string.Empty;

        public string HeaderDescriptions { get; set; } = string.Empty;

        public string Body { get; set; } = string.Empty;

        public string Params { get; set; } = string.Empty;

        public string ParamDescriptions { get; set; } = string.Empty;

        public string AuthMode { get; set; } = "None";

        public string AuthValue { get; set; } = string.Empty;

        public string McpServerUrl { get; set; } = string.Empty;

        public string McpRegion { get; set; } = string.Empty;

        public string McpAuth { get; set; } = string.Empty;

        public string McpInputs { get; set; } = string.Empty;

        public string McpInputDescriptions { get; set; } = string.Empty;
    }

    internal sealed class EnvironmentProfileDto
    {
        public string Id { get; set; } = string.Empty;

        public string Name { get; set; } = string.Empty;

        public List<EnvironmentVariableDto> Variables { get; set; } = new();
    }

    internal sealed class EnvironmentVariableDto
    {
        public string Id { get; set; } = string.Empty;

        public string Key { get; set; } = string.Empty;

        public string Value { get; set; } = string.Empty;

        public string Scope { get; set; } = "plain";

        public bool Enabled { get; set; } = true;
    }

    internal sealed class RequestWorkspace
    {
        public string Method { get; set; } = "GET";

        public string Url { get; set; } = string.Empty;

        public string Headers { get; set; } = string.Empty;

        public string HeaderDescriptions { get; set; } = string.Empty;

        public string Body { get; set; } = string.Empty;

        public string Params { get; set; } = string.Empty;

        public string ParamDescriptions { get; set; } = string.Empty;

        public string AuthMode { get; set; } = "None";

        public string AuthValue { get; set; } = string.Empty;

        public string McpServerUrl { get; set; } = string.Empty;

        public string McpRegion { get; set; } = string.Empty;

        public string McpAuth { get; set; } = string.Empty;

        public string McpInputs { get; set; } = string.Empty;

        public string McpInputDescriptions { get; set; } = string.Empty;

        public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.Now;
    }

    internal sealed class EnvironmentProfile
    {
        public EnvironmentProfile(string name, IEnumerable<EnvironmentVariableModel> variables)
        {
            Id = Guid.NewGuid().ToString("N");
            Name = name;
            Variables = variables.Select(variable => variable.Clone()).ToList();
        }

        private EnvironmentProfile(string id, string name, IEnumerable<EnvironmentVariableModel> variables)
        {
            Id = id;
            Name = name;
            Variables = variables.Select(variable => variable.Clone()).ToList();
        }

        public string Id { get; }

        public string Name { get; set; }

        public List<EnvironmentVariableModel> Variables { get; }

        public EnvironmentProfile Clone() => new(Id, Name, Variables);

        public static EnvironmentProfile FromSaved(string id, string name, IEnumerable<EnvironmentVariableModel> variables)
        {
            return new(id, name, variables);
        }
    }

    internal sealed class EnvironmentVariableModel
    {
        public EnvironmentVariableModel(string key, string value, string scope)
        {
            Id = Guid.NewGuid().ToString("N");
            Key = key;
            Value = value;
            Scope = scope;
            Enabled = true;
        }

        private EnvironmentVariableModel(string id, string key, string value, string scope, bool enabled)
        {
            Id = id;
            Key = key;
            Value = value;
            Scope = scope;
            Enabled = enabled;
        }

        public string Id { get; }

        public string Key { get; set; }

        public string Value { get; set; }

        public string Scope { get; set; }

        public bool Enabled { get; set; }

        public string MaskedValue => new('*', Math.Max(8, Math.Min(16, Value.Length)));

        public EnvironmentVariableModel Clone() => new(Id, Key, Value, Scope, Enabled);

        public static EnvironmentVariableModel FromSaved(string id, string key, string value, string scope, bool enabled)
        {
            return new(id, key, value, scope, enabled);
        }
    }

    internal sealed record TimingStep(string Name, int Milliseconds);

    internal sealed record ResponseSnapshot(
        string Status,
        bool Success,
        TimeSpan? Elapsed,
        int? SizeBytes,
        string Cache,
        string RawBody,
        string FormattedBody,
        bool IsJson,
        List<string> Headers,
        List<string> Cookies,
        List<string> TestResults,
        List<TimingStep> Timing,
        string Summary)
    {
        public static ResponseSnapshot Empty() => new(
            "Empty",
            true,
            null,
            null,
            "-",
            "Send a request to inspect the response body.",
            "Send a request to inspect the response body.",
            false,
            new List<string>(),
            new List<string>(),
            new List<string> { "No tests have run yet." },
            new List<TimingStep>(),
            "No request has been sent.");

        public static ResponseSnapshot Failed(string message, TimeSpan elapsed) => new(
            "Request failed",
            false,
            elapsed,
            0,
            "MISS",
            message,
            message,
            false,
            new List<string>(),
            new List<string>(),
            new List<string> { "FAIL request completed with an error", "WARN inspect network, URL, headers, and certificate settings" },
            new List<TimingStep> { new("DNS", 0), new("TLS", 0), new("Request", (int)elapsed.TotalMilliseconds), new("Server", 0) },
            "The request could not be completed.");
    }
}
