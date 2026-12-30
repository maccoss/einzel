using System.Globalization;

using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;

using Einzel.Commands;
using Einzel.Core.Errors;
using Einzel.Core.Results;
using Einzel.Shell.Presentation;

namespace Einzel.Shell;

/// <summary>The shell's window.</summary>
/// <remarks>
/// <para>
/// Layout and input, and nothing else. Every question about what a model contains, what is
/// wrong with it, or what an edit does goes to <see cref="ModelTreeViewModel"/> and through it
/// to the command layer (UI-1); every action goes through <see cref="ShellSession"/>, which
/// records it as the command line that would repeat it (Amendment 25).
/// </para>
/// <para>
/// <b>Through the session and not around it.</b> The first version of this window called the
/// command objects directly, which drew the same picture and left nothing behind: no journal,
/// so nothing a person did could be undone or seen by an agent on the same model, and no
/// record of the commands, so the window was the one surface whose actions could not be
/// replayed. The session is what makes the window a peer of the CLI rather than a viewer.
/// </para>
/// </remarks>
public sealed partial class MainWindow : Window, IDisposable
{
    private readonly TextBlock _heading;
    private readonly TextBlock _status;
    private readonly SelectableTextBlock _validation;
    private readonly Border _validationBar;
    private readonly Panel _host;
    private readonly ItemsControl _parameters;
    private readonly Button _undo;
    private readonly Button _watch;
    private readonly Button _stop;
    private readonly ItemsControl _legend;
    private readonly Button _openModel;
    private readonly Button _newModel;
    private readonly Button _resultsRun;
    private readonly Button _resultsPreview;
    private readonly Button _regimeInspect;
    private ToggleButton _zoomBox = null!;

    /// <summary>One long run at a time - a watch, a full run or a regime walk - and Stop for a watch.</summary>
    private readonly RunGate _gate = new();

    /// <summary>What a new model can be made from, read from the command layer on first use.</summary>
    private readonly ModelCatalog _catalog = new();

    private ShellSession? _session;
    private ModelTreeViewModel? _tree;
    private ResultsViewModel? _results;
    private RegimeViewModel? _regime;
    private SequenceViewModel? _sequence;
    private ProjectViewModel? _project;
    private ExtensionsViewModel? _extensions;
    private SceneView? _view;

    /// <summary>The panels that have been read since the model last changed.</summary>
    /// <remarks>
    /// The cheap ones - timeline, project, extensions - are read the first time their tab is
    /// opened rather than when the window opens, because each read is journaled as a
    /// command, and a journal that opens with five reads nobody asked for buries the ones
    /// they did. An edit forgets the timeline and the project, which it can change.
    /// </remarks>
    private readonly HashSet<string> _read = new(StringComparer.Ordinal);

    /// <summary>Where a drag in the viewport last was, while one is in progress.</summary>
    private Avalonia.Point? _dragFrom;

    /// <summary>What the drag in progress does.</summary>
    private ViewportDrag _drag;
    private static readonly Cursor OverHandle = new(StandardCursorType.SizeAll);

    /// <summary>Where the drag in progress began.</summary>
    private Avalonia.Point _dragStart;

    /// <summary>Whether the mouse has gone far enough since the press to be dragging.</summary>
    private bool _dragging;

    /// <summary>The cutting plane asked for, made one at a time as it is moved.</summary>
    private readonly CutControl _cut = new();

    private readonly Coalescing _cutting;

    /// <summary>The scene last handed to the view.</summary>
    private ViewportOutcome? _drawn;

    /// <summary>The frame of a watched run the viewport shows, or null while it shows the model's own picture.</summary>
    /// <remarks>
    /// Set by a watch and cleared by the next redraw. A saved picture is drawn from the model by
    /// <c>einzel render still</c>, which has no spelling for an instant of somebody's run, so the
    /// status says when the file is not the packet on the screen.
    /// </remarks>
    private ViewportOutcome? _watched;

    /// <summary>Set while the cut bar is being filled in, so that filling it in asks for nothing.</summary>
    private bool _fillingCut;

    /// <summary>The electrode clicked and the ones hidden.</summary>
    private readonly ElectrodeSelection _electrodes = new();

    /// <summary>The point of the instrument a turning drag turns about: what was under the cursor when it began.</summary>
    private (double X, double Y, double Z)? _pivot;

    /// <summary>The rectangle drawn while a box to enlarge is being dragged out.</summary>
    private Border? _band;

    /// <summary>The widths of the side panels, kept while the picture has the whole window.</summary>
    private GridLength[]? _panelWidths;
    private (double Azimuth, double Elevation) _angles = ViewportPicture.Views["iso"];
    private double _opacity = 1.0;

    /// <summary>Whether flights behind metal are drawn through it; the toolbar's button starts pressed.</summary>
    private bool _throughMetal = true;
    private FlightColoring _coloredBy;

    /// <summary>The redraw, one at a time, with every request made meanwhile folded into one more.</summary>
    /// <remarks>
    /// A redraw is a field solve and a transport, and each edit asks for one. Three quick edits
    /// would otherwise run three solves side by side for two pictures nobody sees - and the
    /// first version did, numbering them so a stale one stood down only after it had paid for
    /// itself.
    /// </remarks>
    private readonly Coalescing _redraw;

    /// <summary>Whether the viewport shows the document as it now stands.</summary>
    /// <remarks>
    /// False from an edit until the redraw it asked for has drawn, and after a redraw that
    /// could not be drawn. A watch is refused while it is false, because its frames are of the
    /// document on disk and would be drawn over the geometry of an earlier one.
    /// </remarks>
    private bool _current;

    /// <summary>Whether the results or the regime panel is showing something an edit would date.</summary>
    private bool _resultsShown;

    private bool _regimeShown;

    /// <summary>Opens the window, on a model if one was named.</summary>
    /// <param name="modelPath">The model document to open, or null for an empty shell.</param>
    public MainWindow(string? modelPath = null)
    {
        InitializeComponent();

        _heading = this.FindControl<TextBlock>("Heading")!;
        _status = this.FindControl<TextBlock>("Status")!;

        // The tip is of the line it was made for, so the next line has none unless it brings one.
        _status.PropertyChanged += (_, e) =>
        {
            if (e.Property == TextBlock.TextProperty)
            {
                ToolTip.SetTip(_status, _statusTip);
                _statusTip = null;
            }
        };
        _validation = this.FindControl<SelectableTextBlock>("Validation")!;
        _validationBar = this.FindControl<Border>("ValidationBar")!;
        _host = this.FindControl<Panel>("ViewportHost")!;
        _parameters = this.FindControl<ItemsControl>("Parameters")!;
        _undo = this.FindControl<Button>("UndoButton")!;
        _watch = this.FindControl<Button>("WatchRun")!;
        _stop = this.FindControl<Button>("StopRun")!;
        _openModel = this.FindControl<Button>("OpenModel")!;
        _newModel = this.FindControl<Button>("NewModel")!;
        _resultsRun = this.FindControl<Button>("ResultsRun")!;
        _resultsPreview = this.FindControl<Button>("ResultsPreview")!;
        _regimeInspect = this.FindControl<Button>("RegimeInspect")!;
        _legend = this.FindControl<ItemsControl>("Legend")!;

        _redraw = new Coalescing(DrawOnceAsync);
        _cutting = new Coalescing(CutOnceAsync);
        _follow = new Coalescing(FollowOnceAsync);
        _trying = new Coalescing(TryOnceAsync);
        _redraw.BusyChanged += (_, _) =>
        {
            UpdateControls();

            // Asked for while the redraw was under way, after it had taken its own question or
            // before it failed: nobody else will answer it.
            if (!_redraw.Busy)
            {
                CutIfOwed();

                TryAfterRedraw();
            }
        };

        // Each of the three long runs closes the tree while it runs: what it runs is the
        // document on disk, and an edit part way through would give a picture or figures of
        // one revision beside a tree of another.
        _gate.Changed += (_, _) => UpdateControls();

        // The one update check this process makes (UPD-1), in the background, for an installed
        // copy only. A restart into a new version is refused while a run holds the gate or a redraw is
        // solving (UPD-6).
        var updates = this.FindControl<UpdateNoticeBar>("UpdateNotice")!;
        _gate.Changed += (_, _) => updates.Refresh();
        _redraw.BusyChanged += (_, _) => updates.Refresh();
        updates.Attach(Einzel.Update.UpdateCheck.ForThisCopy(), () => _gate.Busy || _redraw.Busy, () => _text?.HoldsRestart);

        Wire();
        Open(modelPath);
    }

    private void InitializeComponent() => AvaloniaXamlLoader.Load(this);

    /// <summary>Connects the controls, once, whatever is later drawn behind them.</summary>
    private void Wire()
    {
        // Amendment 25: each of these is a camera, not a capability, so none of them needs
        // a command spelling - what a named view changes is where somebody is standing.
        // Turned to the way this instrument runs, by the command layer: `--view side` is a
        // fixed axis, which on an instrument built along z is its end. A saved picture spells
        // its camera out, so what is on the screen is still what the command draws.
        Named("ViewIso", v => v.Iso);
        Named("ViewSide", v => v.Side);
        Named("ViewTop", v => v.Top);
        Named("ViewEnd", v => v.End);

        this.FindControl<Button>("ViewFit")!.Click += (_, _) => _view?.Fit(_view.View);

        _zoomBox = this.FindControl<ToggleButton>("ZoomBox")!;

        var pictureOnly = this.FindControl<ToggleButton>("PictureOnly")!;
        pictureOnly.IsCheckedChanged += (_, _) => GiveThePictureTheWindow(pictureOnly.IsChecked == true);

        this.FindControl<MenuItem>("SavePicture")!.Click += (_, _) => _ = SavePictureAsync();

        var transparent = this.FindControl<ToggleButton>("Transparent")!;

        transparent.IsCheckedChanged += (_, _) =>
        {
            _opacity = transparent.IsChecked == true ? 0.35 : 1.0;

            if (_view is { } view)
            {
                view.ConductorOpacity = _opacity;
            }

            ShowBehindMetalKey();
        };

        var hiddenIons = this.FindControl<ToggleButton>("ThroughMetal")!;

        hiddenIons.IsCheckedChanged += (_, _) =>
        {
            _throughMetal = hiddenIons.IsChecked == true;

            if (_view is { } view)
            {
                view.FlightsThroughMetal = _throughMetal;
            }

            ShowBehindMetalKey();
        };

        var colored = this.FindControl<ComboBox>("ColorIons")!;

        colored.ItemsSource = Words.Colorings;
        colored.SelectedIndex = (int)_coloredBy;
        colored.SelectionChanged += (_, _) =>
        {
            if (colored.SelectedIndex >= 0)
            {
                _coloredBy = (FlightColoring)colored.SelectedIndex;
                ShowColoring();
            }
        };

        WireCut();
        WirePlay();

        _electrodes.Changed += (_, _) => ShowElectrode();
        WirePlaces();
        WireMeasure();
        WireFlight();
        WireElectrodes();
        this.FindControl<Button>("HideElectrode")!.Click += (_, _) => _electrodes.Hide();
        this.FindControl<Button>("HideElectrodeGroup")!.Click += (_, _) => _electrodes.HideGroup();
        this.FindControl<Button>("ShowElectrodes")!.Click += (_, _) => _electrodes.ShowAll();

        _watch.Click += (_, _) => _ = WatchAsync();
        _stop.Click += (_, _) =>
        {
            // One Stop for whichever long run holds the gate. What it promises differs by
            // run, and the gate says which; a run in a panel says it on the panel's own line
            // as well, which is the one beside the figures somebody is waiting for.
            if (_gate.Stop() && _gate.StoppingStatus is { } stopping)
            {
                _status.Text = stopping;

                switch (_gate.Running)
                {
                    case HeavyRun.Results:
                        Text("ResultsStatus", stopping);
                        break;

                    case HeavyRun.Regime:
                        Text("RegimeStatus", stopping);
                        break;

                    case HeavyRun.Compare:
                        Text("CompareStatus", stopping);
                        break;

                    case HeavyRun.Mesh:
                        Text("ResultsCostSays", stopping);
                        break;

                    case HeavyRun.Scan:
                        Text("ScanStatus", stopping);
                        break;

                    case HeavyRun.Project:
                        Text("ProjectStatus", stopping);
                        break;
                }
            }
        };
        _undo.Click += (_, _) => Undo();
        this.FindControl<Button>("RedoButton")!.Click += (_, _) => Redo();

        _openModel.Click += (_, _) => _ = OpenFromPickerAsync();
        Catalog("NewFromTemplate", ModelSource.Template);
        Catalog("NewFromExample", ModelSource.Example);

        _resultsRun.Click += (_, _) => _ = ResultsAsync(preview: false);
        _resultsPreview.Click += (_, _) => _ = ResultsAsync(preview: true);
        _regimeInspect.Click += (_, _) => _ = RegimeAsync();
        this.FindControl<Button>("SequenceRead")!.Click += (_, _) => Read("Sequence");
        WireLeavingRelease();
        WireSequence();
        this.FindControl<Button>("ProjectRead")!.Click += (_, _) => Read("Project");
        this.FindControl<Button>("ExtensionsRead")!.Click += (_, _) => Read("Extensions");

        WirePlots();
        WireSurface();
        WireLine();
        WireCompare();
        WireExtensions();
        WireText();
        WireStart();
        WireProject();

        // A list's choice changing bubbles up as the same event, so only the tabs' own counts.
        this.FindControl<TabControl>("Panels")!.SelectionChanged += (_, e) =>
        {
            if (ReferenceEquals(e.Source, this.FindControl<TabControl>("Panels")))
            {
                ReadIfUnread();
                ShowLine();
            }
        };

        // The viewport's gestures, on the panel that holds it. The panel is given its
        // background here, beside the handlers that depend on it, because a panel with none
        // is not something the pointer can be over: the picture is drawn by the compositor
        // and the scale over it takes no input, so nothing else in the panel is hit either,
        // and a press goes to whatever is behind. The background was once in the markup, a
        // layout change moved it to the panel's parent, and from then until this line the
        // mouse did nothing over the picture.
        _host.Background = Brushes.White;
        _host.PointerPressed += OnViewportPressed;
        _host.PointerMoved += OnViewportMoved;
        _host.PointerExited += (_, _) => ReadAt(null);
        _host.PointerReleased += OnViewportReleased;
        _host.PointerCaptureLost += (_, _) => EndDrag();
        _host.PointerWheelChanged += OnViewportWheel;
        _host.DoubleTapped += OnViewportDoubleTapped;

        // On the list rather than in the template, so every row's box reports here whatever
        // the list has been rebuilt into. Tunneling for the keys, because a text box may
        // take Enter for itself before it bubbles.
        _parameters.AddHandler(InputElement.KeyDownEvent, OnValueKey, RoutingStrategies.Tunnel);
        _parameters.AddHandler(InputElement.LostFocusEvent, OnValueLeft, RoutingStrategies.Bubble);
        _parameters.AddHandler(InputElement.GotFocusEvent, OnValueEntered, RoutingStrategies.Bubble);
        _parameters.AddHandler(SelectingItemsControl.SelectionChangedEvent, OnWordChosen, RoutingStrategies.Bubble);
        WireSettings();
        WireNamedList(_kinds);
        WireNamedList(_planes);
        WireNamedList(_magnets);
        WireRecorded();
        WireNewSetting();
        WireExpected();
        WireGasFiles();

        var groups = this.FindControl<ListBox>("SettingGroups")!;
        var search = this.FindControl<TextBox>("ParameterSearch")!;
        var calculated = this.FindControl<CheckBox>("ShowCalculated")!;

        search.TextChanged += (_, _) => Listing(tree => tree.Search = search.Text ?? string.Empty);
        calculated.IsCheckedChanged += (_, _) => Listing(tree => tree.ShowCalculated = calculated.IsChecked == true);
        groups.SelectionChanged += (_, _) =>
        {
            if (groups.SelectedItem is string group)
            {
                // A search looks through every group, so choosing one ends it.
                search.Text = string.Empty;
                Listing(tree => tree.Group = group);

                // The other groups always say what a value is calculated from.
                calculated.IsVisible = group == ParameterRow.Instrument;
            }
        };

        void Listing(Action<ModelTreeViewModel> change)
        {
            if (_tree is { } tree)
            {
                change(tree);
                this.FindControl<TextBlock>("ParameterCount")!.Text = tree.ListedText;
                ShowNamedList(_kinds);
                ShowNamedList(_planes);
                ShowNamedList(_magnets);
                ShowRecorded();
                ShowGasFiles();
                ShowNewSetting();
            }
        }

        // The keys every other program answers to. A text box takes Ctrl+Z for its own typing
        // first, and handles it, so this is the model's undo only where nothing is being typed.
        KeyDown += (_, e) =>
        {
            if (e.Handled)
            {
                return;
            }

            if (e.Key == Key.Escape && LeaveMeasure())
            {
                e.Handled = true;
                return;
            }

            switch (ShortcutOf(e))
            {
                case Shortcut.Undo when _undo.IsEnabled:
                    Undo();
                    e.Handled = true;
                    break;

                case Shortcut.Redo when this.FindControl<Button>("RedoButton")!.IsEnabled:
                    Redo();
                    e.Handled = true;
                    break;

                case Shortcut.Open when _openModel.IsEnabled:
                    _ = OpenFromPickerAsync();
                    e.Handled = true;
                    break;

                case Shortcut.Keep when _text?.Edited == true:
                    KeepText();
                    e.Handled = true;
                    break;

                case Shortcut.Find:
                    search.Focus();
                    search.SelectAll();
                    e.Handled = true;
                    break;
            }
        };

        // The catalog's entries as a submenu, read when the menu is first opened rather than
        // when the window opens: the list is the command layer's, and a window that has not
        // been asked for it has no reason to read it.
        void Catalog(string name, ModelSource source)
        {
            var menu = this.FindControl<MenuItem>(name)!;
            var read = false;

            // A placeholder so the submenu arrow shows before the list has been read.
            menu.ItemsSource = new[] { new MenuItem { Header = "...", IsEnabled = false } };

            menu.SubmenuOpened += (_, _) =>
            {
                if (read)
                {
                    return;
                }

                try
                {
                    menu.ItemsSource = _catalog.Of(source)
                        .Select(entry =>
                        {
                            var item = new MenuItem { Header = entry.Name };

                            if (!string.IsNullOrEmpty(entry.Description))
                            {
                                ToolTip.SetTip(item, entry.Description);
                            }

                            item.Click += (_, _) => _ = CreateAsync(source, entry.Name);

                            return item;
                        })
                        .ToList();

                    read = true;
                }
                catch (Exception refused)
                {
                    _status.Text = "Could not read the catalog: " + Reason(refused);
                }
            };
        }

        void Named(string name, Func<InstrumentViews, (double Azimuth, double Elevation)> which) =>
            this.FindControl<Button>(name)!.Click += (_, _) =>
            {
                if (_drawn is not { } drawn)
                {
                    return;
                }

                _angles = which(ViewportPicture.ViewsFor(drawn));

                // Fitted exactly, leaving nothing of an orbit, a zoom or a pan behind: a
                // named view is the same picture every time it is pressed.
                _view?.Fit(_angles);
            };
    }

    /// <summary>Opens a model, or says why it could not be.</summary>
    /// <param name="modelPath">The model document, or null for an empty shell.</param>
    /// <remarks>
    /// <para>
    /// <b>Who is at the keyboard is declared here and nowhere else.</b> MCP-1's attribution
    /// comes from the party rather than from an argument on each action, for the same reason
    /// the MCP server takes it from the <c>initialize</c> handshake: an author supplied per
    /// action is a signature, and a signature can be filled in with somebody else's name.
    /// The name is the operating-system user, because the shell is a person's window on
    /// their own machine and asking would be ceremony.
    /// </para>
    /// <para>
    /// The tree is read on the UI thread, because it compiles the document and solves
    /// nothing; the picture is drawn off it, because drawing flies the bundle.
    /// </para>
    /// </remarks>
    private void Open(string? modelPath)
    {
        if (string.IsNullOrWhiteSpace(modelPath))
        {
            _heading.Text = "Einzel";
            _status.Text = "No model open.";
            ShowStart(true);
            UpdateControls();
            return;
        }

        Adopt(() => new ShellSession(modelPath, Person()), modelPath);
    }

    /// <summary>Who is at the keyboard: the operating-system user, as a person.</summary>
    private static JournalAuthor Person() => new(Environment.UserName, AuthorKind.Human);

    /// <summary>Asks for a model document and opens it.</summary>
    /// <remarks>
    /// Recorded as <c>einzel validate</c> by the session, as a model named on the command line
    /// is: opening reads and checks the document and changes nothing, so there is no mutation
    /// to journal and no "open" verb to invent.
    /// </remarks>
    private async Task OpenFromPickerAsync()
    {
        if (_gate.Busy)
        {
            return;
        }

        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Open a model document",
            AllowMultiple = false,
            FileTypeFilter =
            [
                new FilePickerFileType("Einzel model") { Patterns = ["*.json"] },
                FilePickerFileTypes.All,
            ],
        }).ConfigureAwait(true);

        if (files is not [var file])
        {
            return;
        }

        if (file.TryGetLocalPath() is not { } path)
        {
            _status.Text = "Could not open this: it is not a file on this machine, and a model "
                + "is resolved against its own directory.";
            return;
        }

        Open(path);
    }

    /// <summary>Asks where a new model goes, writes it from the catalog, and opens it.</summary>
    /// <param name="source">Template or example.</param>
    /// <param name="name">Which one.</param>
    /// <remarks>
    /// Written by the same command object <c>einzel new</c> calls, and journaled as that
    /// line - see <see cref="ShellSession.New"/>. An existing file is refused by the command
    /// rather than overwritten, and the refusal is shown.
    /// </remarks>
    private async Task CreateAsync(ModelSource source, string name)
    {
        if (_gate.Busy)
        {
            return;
        }

        var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = source == ModelSource.Template
                ? "New model from the template " + name
                : "New model from the example " + name,
            SuggestedFileName = ModelCatalog.SuggestedFileName(name),
            DefaultExtension = "json",
            ShowOverwritePrompt = false,
            FileTypeChoices = [new FilePickerFileType("Einzel model") { Patterns = ["*.json"] }],
        }).ConfigureAwait(true);

        if (file?.TryGetLocalPath() is not { } destination)
        {
            return;
        }

        // Built once inside New so that a model which fails to open is removed again rather than
        // left to block the retry with "already exists"; Adopt then builds the tree it shows.
        Adopt(
            () => ShellSession.New(destination, source, name, Person(), s =>
            {
                _ = new ModelTreeViewModel(s);
                return s;
            }),
            destination);
    }

    /// <summary>Makes a session the one the window is looking at, or says why it could not be.</summary>
    /// <param name="open">Builds the session; may throw a refusal.</param>
    /// <param name="described">What is being opened, for the message when it cannot be.</param>
    /// <remarks>
    /// <para>
    /// <b>A model that cannot be opened leaves the open one open.</b> Named rather than
    /// swallowed: a window that went empty because the model was refused looks exactly like
    /// one that went empty because the renderer failed, and only one of those is the reader's
    /// to fix.
    /// </para>
    /// <para>
    /// <b>Every panel is rebuilt over the new session</b>, and the viewport is emptied until
    /// the new model draws, so nothing of the previous model is left showing beside the tree
    /// of the next.
    /// </para>
    /// </remarks>
    private void Adopt(Func<ShellSession> open, string described)
    {
        if (_gate.Busy)
        {
            return;
        }

        if (_text?.MayLeave("opening another model") == false)
        {
            ShowTextState();
            ShowTextTab();
            return;
        }

        ShellSession session;
        ModelTreeViewModel tree;

        try
        {
            session = open();
            tree = new ModelTreeViewModel(session);
        }
        catch (Exception refused)
        {
            _status.Text = "Could not open " + described + ": " + Reason(refused)
                + (_session is { } still ? "   ·   still showing " + still.Journal.ModelPath : string.Empty);
            UpdateControls();
            return;
        }

        _session = session;
        _tree = tree;
        _recent.Opened(session.Journal.ModelPath);
        ShowStart(false);
        _heading.Text = Path.GetFileName(session.Journal.ModelPath);
        ToolTip.SetTip(_heading, session.Journal.ModelPath);
        Title = "Einzel - " + Path.GetFileName(session.Journal.ModelPath);

        // Whatever the last model left showing goes with it.
        _current = false;
        _dragged.Forget();
        _watched = null;
        KeptTrial();
        ForgetSlider();
        _trial.Reset();
        _read.Clear();
        _resultsShown = false;
        _regimeShown = false;
        this.FindControl<Border>("ResultsTaint")!.IsVisible = false;

        if (_view is not null)
        {
            _host.Children.Clear();
            _view = null;
            _ions = null;
            _drawn = null;
            PlayedAgain(null);
            _electrodes.Show(null);
            ShowPlace(null);
            OnScreen(null);
            _cut.Forget();
            this.FindControl<ToggleButton>("CutOpen")!.IsChecked = false;
        }

        // The legend describes the picture, and there is none until the new model draws.
        ShowLegend(null);

        _tree.ShowCalculated = this.FindControl<CheckBox>("ShowCalculated")!.IsChecked == true;
        this.FindControl<TextBox>("ParameterSearch")!.Text = string.Empty;
        _parameters.ItemsSource = _tree.Listed;

        var groups = this.FindControl<ListBox>("SettingGroups")!;
        var opensOn = _tree.Group;

        groups.ItemsSource = _tree.Groups;
        groups.SelectedItem = opensOn;
        this.FindControl<ItemsControl>("JournalList")!.ItemsSource = _tree.Journal;
        this.FindControl<ItemsControl>("CommandList")!.ItemsSource = _tree.Commands;

        _editor = new ElectrodeEditor(_session);
        _places = new PlaceEditor(_session);
        this.FindControl<ToggleButton>("AddElectrode")!.IsChecked = false;
        _results = new ResultsViewModel(_session);
        _regime = new RegimeViewModel(_session);
        _sequence = new SequenceViewModel(_session);
        _recorded = new RecordedSourceViewModel(_session);
        _gasFiles = new GasFilesViewModel(_session);
        _project = new ProjectViewModel(_session);
        _extensions = new ExtensionsViewModel(_session);
        AdoptPlots(_session);
        AdoptText(_session);
        ForgetSurface();
        ForgetLine();
        ForgetCompare();
        Text("ResultsCostSays", string.Empty);

        Items("ResultsList", _results.Rows);
        Items("ResultsWarnings", _results.Warnings);
        Items("RegimeGrid", _regime.Samples);
        Items("ExcursionList", _regime.Excursions);
        this.FindControl<TextBlock>("ExcursionHeading")!.IsVisible = false;
        this.FindControl<ScrollViewer>("RegimeTable")!.IsVisible = false;
        Items("RegimeWarnings", _regime.Warnings);
        Items("PhaseList", _sequence.Phases);
        OpenNamedList(_kinds, new IonKindsViewModel(_session));
        OpenNamedList(_planes, new PlanesViewModel(_session));
        OpenNamedList(_magnets, new MagnetsViewModel(_session));
        Items("GasFiles", _gasFiles.Rows);
        Text("SequenceRefused", string.Empty);
        this.FindControl<TextBlock>("SequenceRefused")!.IsVisible = false;
        _left = null;
        Items("SequenceWarnings", _sequence.Warnings);
        Items("ProjectModels", _project.Models);
        Items("ProjectContents", _project.Contents);
        Items("ProjectWarnings", _project.Warnings);
        Items("ProjectChecks", _project.Checks);
        this.FindControl<ScrollViewer>("ProjectChecksPart")!.IsVisible = false;
        Items("ExtensionGrid", _extensions.Extensions);
        Items("ExtensionUnenforced", _extensions.Unenforced);

        Text("ResultsStatus", _results.Status);
        Text("RegimeStatus", _regime.Status);
        Text("SequenceStatus", _sequence.Status);
        Text("ProjectStatus", _project.Status);
        Text("ExtensionStatus", _extensions.Status);
        Text("ExtensionInterpreter", string.Empty);
        SayTried(string.Empty);

        ShowTree(refused: false);
        ReadIfUnread();

        _ = _redraw.RequestAsync();
    }

    /// <summary>
    /// Builds the scene through the session and puts it in the viewport.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>UI-1 is the whole of this method.</b> The window does not parse the document, does
    /// not extract a conductor surface and does not fly an ion: the session calls
    /// <see cref="ViewportCommand"/> and the window draws what comes back. A viewport that
    /// integrated its own trajectories would be a second transport implementation, which is
    /// how <c>run</c> and <c>test</c> came to disagree twice.
    /// </para>
    /// <para>
    /// <b>An edit that leaves the model invalid leaves the picture as it was</b>, and says so.
    /// The tree stands with the complaint against it - taint, never block - but there is no
    /// field to draw for a model that does not compile, and blanking the viewport would hide
    /// the instrument a person is in the middle of changing.
    /// </para>
    /// </remarks>
    private async Task DrawOnceAsync()
    {
        if (_session is not { } session)
        {
            return;
        }

        var path = session.Journal.ModelPath;

        _status.Text = "Solving the field and flying the ions...";

        Task<ViewportOutcome> drawing;

        try
        {
            drawing = session.ViewportAsync();
        }
        catch (Exception refused)
        {
            _current = false;
            ShowUnmoved();
            _status.Text = "Could not draw this model: " + Reason(refused);
            return;
        }

        // The command was recorded when the redraw started, so it is listed now rather than
        // after a solve that may take a minute.
        _tree?.RefreshHistory();

        ViewportOutcome outcome;

        // Beside a picture of the drag that has just ended this one is slow for a reason of its own.
        var (clock, alone, held) = (System.Diagnostics.Stopwatch.StartNew(), !_follow.Busy && !_trying.Busy, session.Solves);
        var (solved, reused) = (held.Solved, held.Reused);

        try
        {
            outcome = await drawing.ConfigureAwait(true);
        }
        catch (Exception refused)
        {
            if (!ReferenceEquals(session, _session))
            {
                // Another model was opened while this one solved; its redraw is owed and
                // reports for itself.
                return;
            }

            _current = false;

            // The picture that followed the drag is of a model nobody could draw again.
            ShowUnmoved();
            _status.Text = (_view is null
                ? "Could not draw this model: "
                : "The viewport still shows the model as it last drew, because this one "
                    + "could not be: ")
                + Reason(refused);

            return;
        }

        if (!ReferenceEquals(session, _session))
        {
            // A picture of the model the window has just stopped looking at. The redraw the
            // new model asked for runs next and draws it.
            return;
        }

        if (alone)
        {
            _trial.Redrew(clock.Elapsed, session.FieldTook, solved: held.Solved != solved, reused: held.Reused != reused);
        }

        // The new scene's own cut, made before it is drawn, so the two arrive together.
        ViewportCut? cut = null;
        string? uncut = null;
        var asked = _cut.Asked;

        if (_cut.On)
        {
            try
            {
                cut = await Task.Run(_cut.Making(outcome, Matrix(outcome))).ConfigureAwait(true);
            }
            catch (Exception refused)
            {
                uncut = Reason(refused);
            }

            if (!ReferenceEquals(session, _session))
            {
                return;
            }
        }

        _cut.Show(cut, asked);
        Draw(path, outcome);

        // After the drawing's own line, which would otherwise replace it.
        if (uncut is not null)
        {
            _status.Text += "   ·   could not cut it open: " + uncut;
        }

        _current = true;
    }

    /// <summary>Puts a measured scene into the window.</summary>
    /// <param name="modelPath">The model document that was drawn.</param>
    /// <param name="outcome">What the command layer produced.</param>
    /// <remarks>
    /// On the UI thread, and separate from the measuring so that the split between what is
    /// computed and what is displayed is visible rather than implied.
    /// </remarks>
    private void Draw(string modelPath, ViewportOutcome outcome)
    {
        // The cut as it now stands, not as it was asked for: closed meanwhile, there is none.
        var cut = _cut.Cut;

        _drawn = outcome;
        _dragged.Forget();
        _watched = null;

        if (_view is null)
        {
            _angles = ViewportPicture.ViewsFor(outcome).Iso;
            _view = new SceneView { Scene = outcome, View = _angles, ConductorOpacity = _opacity, Cut = cut, FlightsThroughMetal = _throughMetal, FlightsColoredBy = _coloredBy };
            _host.Children.Add(_view);

            // Over the viewport, so it is never hidden by the instrument and never takes a click.
            _host.Children.Add(new ScaleOverlay(_view));
            _ions = new IonOverlay(_view);
            _host.Children.Add(_ions);
        }
        else
        {
            _view.Replace(outcome, cut);
        }

        _places?.Show(outcome);
        OnScreen(outcome);
        _electrodes.Show(outcome);
        ShowCut();
        PlayedAgain(outcome);

        _heading.Text = Words.Heading(outcome);

        // What the ions did, RND-8's answer included: a model stepped as a density has no
        // flights, and saying so is different from having drawn none. The command that made the
        // picture is in the journal.
        _status.Text = Words.Picture(outcome) + Worst(outcome.Warnings);

        ShowLegend(outcome);
    }

    /// <summary>The legend under the viewport, saying what the colors in it mean.</summary>
    /// <remarks>
    /// <b>Rebuilt whenever a new outcome is shown, including none.</b> The rows are
    /// <see cref="LegendRow.RowsFor"/>'s answer for it, so a viewport that has been emptied
    /// has no legend and a frame whose colored content differs from the last is described by
    /// its own scales rather than the pre-watch ones.
    /// </remarks>
    private void ShowLegend(ViewportOutcome? outcome)
    {
        var rows = LegendRow.RowsFor(outcome, outcome is null ? null : _cut.Cut, _coloredBy);

        _legend.ItemsSource = rows;
        _legend.IsVisible = rows.Count > 0;

        var stops = StopKeyRow.RowsFor(outcome);

        this.FindControl<ItemsControl>("StopKey")!.ItemsSource = stops;
        this.FindControl<DockPanel>("StopKeyBar")!.IsVisible = stops.Count > 0;

        var ions = StopKeyRow.IonRowsFor(outcome, _coloredBy);

        this.FindControl<ItemsControl>("IonKey")!.ItemsSource = ions;
        this.FindControl<DockPanel>("IonKeyBar")!.IsVisible = ions.Count > 0;
        this.FindControl<ComboBox>("ColorIons")!.IsEnabled = outcome is { Trajectories.Count: > 0 };
        ShowBehindMetalKey();

        // The picture under a pointer that has not moved is another one now, and so is the field a line is drawn from.
        ReadAt(_pointer);
        LineOf(outcome);
    }

    /// <summary>Colors the flights as chosen, and the ions on them, and rewrites the key to match.</summary>
    /// <remarks>The legend is of the scene the view holds: while an electrode is dragged, that is the moved one.</remarks>
    private void ShowColoring()
    {
        if (_view is not { } view)
        {
            return;
        }

        view.FlightsColoredBy = _coloredBy;
        _ions?.InvalidateVisual();
        ShowLegend(_drawn is null ? null : _watched ?? view.Scene);
    }

    /// <summary>Says what a pale line over an electrode is, while any can be drawn.</summary>
    private void ShowBehindMetalKey()
    {
        var (r, g, b) = ViewportPicture.ThroughMetal;

        this.FindControl<Border>("BehindMetalSwatch")!.Background = new SolidColorBrush(Color.FromRgb(
            (byte)Math.Round(255 * r), (byte)Math.Round(255 * g), (byte)Math.Round(255 * b)));

        // Colored by anything but energy, such a line is a paler form of its flight's own color,
        // which no one swatch shows.
        this.FindControl<Border>("BehindMetalPatch")!.IsVisible = _coloredBy == FlightColoring.Energy;
        this.FindControl<TextBlock>("BehindMetalText")!.Text = _coloredBy == FlightColoring.Energy ? "behind metal" : "paler behind metal";
        this.FindControl<StackPanel>("BehindMetalKey")!.IsVisible =
            _throughMetal && _opacity >= 1.0 && _drawn is { Conductors.Count: > 0, Trajectories.Count: > 0 };
    }

    /// <summary>Runs the model's transport, filling the viewport as it goes.</summary>
    /// <remarks>
    /// <para>
    /// <b>On a background thread, because the run is the length of the physics.</b> A TIMS
    /// elution is twenty minutes; a window that computed it on the UI thread would be a
    /// window that stopped responding for twenty minutes, which is exactly the state this
    /// button exists to replace.
    /// </para>
    /// <para>
    /// <b>The tree is closed to edits while it runs.</b> The run is of the document as it was
    /// when the button was pressed, and an edit part way through would leave the viewport
    /// drawing frames of one instrument over the geometry of another.
    /// </para>
    /// <para>
    /// <b>And it does not start until the viewport shows the document as it stands</b> - not
    /// while an edit's redraw is still computing, and not after one that could not be drawn.
    /// The watch runs the document on disk, so starting it early would draw its packet over
    /// the geometry of the model before the edit. Since the tree is closed while a watch runs,
    /// no redraw can be asked for until it ends, and none can replace its last frame.
    /// </para>
    /// <para>
    /// <b>A trajectory model is refused rather than watched</b>, by the command layer and
    /// with a reason: a flight finishes faster than a viewport could draw it part way
    /// through, so the whole bundle arriving at once is sooner than the first frame of a
    /// watch would be. The refusal is shown rather than swallowed - a button that appears
    /// to do nothing is worse than one that says why it did not.
    /// </para>
    /// </remarks>
    private async Task WatchAsync()
    {
        if (_session is null || _view is not { } view || _redraw.Busy || !_current)
        {
            return;
        }

        using var lease = _gate.TryBegin(HeavyRun.Watch);

        if (lease is null)
        {
            return;
        }

        _status.Text = "einzel run " + _session.Journal.ModelPath
            + " --progress 5   ·   solving, then stepping";

        var watcher = new Watcher(
            frame => Dispatcher.UIThread.Post(() =>
            {
                view.Show(frame);
                ShowLegend(frame);
                _watched = frame;
            }),
            TimeSpan.FromMilliseconds(400));

        try
        {
            var running = _session.WatchAsync(watcher, lease.Stopping);

            _tree?.RefreshHistory();

            var final = await running.ConfigureAwait(true);

            // The last frame that held a packet, not the last frame: a run whose ions all
            // arrived ends with an empty box.
            var shown = watcher.LastWithPacket ?? final;

            if (watcher.LastWithPacket is { } held)
            {
                view.Show(held);
                ShowLegend(held);
                _watched = held;
            }

            // Counted off the frame ACTUALLY SHOWN rather than off the final bundle. A run
            // whose ions arrived ends empty, so reading the count from `final` printed
            // "0 density contours" over a viewport displaying five - a number describing
            // something other than the picture beside it.
            var drawn = shown.Density.Count > 0
                ? string.Create(
                    CultureInfo.InvariantCulture,
                    $"{shown.Density.Count} density contours at the last frame with a packet")
                : "no packet remained at any frame";

            _status.Text = "run finished · " + drawn + Worst(final.Warnings);
        }
        catch (OperationCanceledException)
        {
            // A stopped watch is not a failure and the packet it drew is not wrong; it is
            // incomplete, which the status line says rather than the drawing being cleared -
            // clearing it would throw away the one thing that was gained.
            if (watcher.LastWithPacket is { } held)
            {
                view.Show(held);
                ShowLegend(held);
                _watched = held;
            }

            _status.Text = "stopped - the packet drawn is where the run had got to, not where it ends";
        }
        catch (Exception refused)
        {
            _status.Text = "Cannot watch this run: " + Reason(refused);
        }
    }

    /// <inheritdoc />
    /// <remarks>
    /// <b>A run outliving its window would keep stepping a transport nobody can see</b>, and
    /// on a driven diffusive model that is hours of a core. A watch, a full run and a regime
    /// walk are each told to stop, and end where they next hear it; a field solve in progress
    /// is not interrupted, but its worker is a background thread, so the process does not wait
    /// for it.
    /// </remarks>
    protected override void OnClosed(EventArgs e)
    {
        Dispose();

        base.OnClosed(e);
    }

    /// <summary>Stops whichever long run is still going, and admits no further run.</summary>
    public void Dispose() => _gate.Dispose();

    /// <summary>Enables what may be pressed now, and nothing else.</summary>
    private void UpdateControls()
    {
        // One long run at a time, whichever it is: each holds a whole solve, and the review
        // that found Watch pressable while the results ran found the reverse as well.
        var idle = !_gate.Busy;

        _watch.IsEnabled = _session is not null
            && _view is not null
            && _current
            && !_redraw.Busy
            && idle;

        _stop.IsEnabled = _gate.CanStop;

        _resultsRun.IsEnabled = _resultsPreview.IsEnabled = _regimeInspect.IsEnabled =
            this.FindControl<Button>("ScanRun")!.IsEnabled =
            this.FindControl<Button>("ResultsCost")!.IsEnabled = this.FindControl<Button>("ResultsSolve")!.IsEnabled =
            this.FindControl<Button>("ResultsMesh")!.IsEnabled = this.FindControl<Button>("CompareRun")!.IsEnabled =
            this.FindControl<Button>("ScanUse")!.IsEnabled =
            _session is not null && idle;

        // A different model may not be opened under a run of this one: its panels would be
        // filled with figures of the model the window had stopped looking at.
        _openModel.IsEnabled = _newModel.IsEnabled = idle;

        _parameters.IsEnabled = idle;
        this.FindControl<ItemsControl>("PhaseList")!.IsEnabled = idle;
        this.FindControl<Button>("SequenceAdd")!.IsEnabled = idle && _session is not null;
        this.FindControl<StackPanel>("ElectrodeMoving")!.IsEnabled = this.FindControl<StackPanel>("ElectrodeSetting")!.IsEnabled = this.FindControl<Border>("AddCard")!.IsEnabled = idle;
        this.FindControl<ToggleButton>("AddElectrode")!.IsEnabled = idle && _session is not null;
        _undo.IsEnabled = idle && _tree?.CanUndo == true;
        this.FindControl<Button>("RedoButton")!.IsEnabled = idle && _tree?.CanRedo == true;
        this.FindControl<Button>("SaveMenu")!.IsEnabled = _session is not null;
        this.FindControl<MenuItem>("SaveCopy")!.IsEnabled = this.FindControl<MenuItem>("SaveSection")!.IsEnabled =
            this.FindControl<MenuItem>("ExportField")!.IsEnabled = this.FindControl<MenuItem>("ExportMesh")!.IsEnabled =
            this.FindControl<Button>("ProjectTest")!.IsEnabled = this.FindControl<Button>("ProjectVerify")!.IsEnabled =
            this.FindControl<Button>("ProjectDoctor")!.IsEnabled = this.FindControl<ItemsControl>("ExtensionGrid")!.IsEnabled =
            this.FindControl<Button>("ProjectReport")!.IsEnabled = this.FindControl<ItemsControl>("ProjectModels")!.IsEnabled =
            _session is not null && idle;
        ShowTextState();
    }

    /// <summary>Reverses the most recent edit that still stands.</summary>
    private void Undo() => Walk(tree => tree.Undo());

    /// <summary>Puts back the edit undone last.</summary>
    private void Redo() => Walk(tree => tree.Redo());

    private void Walk(Func<ModelTreeViewModel, bool> step)
    {
        if (_tree is null || _gate.Busy)
        {
            return;
        }

        var shown = _session?.Journal.Content;
        var undone = step(_tree);
        var changed = undone || _session?.Journal.Content != shown;

        if (changed)
        {
            _current = false;
        }

        ShowTree(refused: !undone);

        if (changed)
        {
            Changed();
            _ = _redraw.RequestAsync();
        }
    }

    /// <summary>Runs the model, or previews it, and shows its figures by accuracy class.</summary>
    /// <param name="preview">Whether to use the cheap, permanently marked tier.</param>
    /// <remarks>
    /// <para>
    /// <b>In the background, because a run is the length of the physics.</b> The WPF shell ran
    /// it on its UI thread behind a wait cursor, which on a volume model is minutes of a window
    /// that does not answer. The figures are filled in on this thread once the run returns.
    /// </para>
    /// <para>
    /// <b>The tree is closed while it runs</b>, because a run is of the document on disk and
    /// an edit part way through would give figures of one revision beside a tree of another.
    /// An agent on the same session can still edit the file; the command checks that the run
    /// was of the text it read and refuses rather than mixing two revisions.
    /// </para>
    /// <para>
    /// <b>A full run stores a result, so the project view is read again</b> - its state for
    /// this model has just changed from "not run" or "stale" to "current", and a project tab
    /// still saying otherwise would be describing the folder before the run.
    /// </para>
    /// <para>
    /// <b>Stop ends it, cooperatively</b>: the gate's token goes to the view model and from
    /// there to the command, which hears it where the run reports and between figures. What
    /// the panel showed before stays, and the line says it was stopped. What the run is doing
    /// is shown as it does it, so somebody deciding whether to press Stop can see whether it
    /// is part way through a solve that will not be interrupted.
    /// </para>
    /// </remarks>
    private async Task ResultsAsync(bool preview)
    {
        if (_results is null || _session is null)
        {
            return;
        }

        var taint = this.FindControl<Border>("ResultsTaint")!;

        using var lease = _gate.TryBegin(HeavyRun.Results);

        if (lease is null)
        {
            return;
        }

        Text("ResultsStatus", preview ? "previewing..." : "running - the same work einzel run does...");

        try
        {
            var refreshing = _results.RefreshAsync(
                preview, Doing("ResultsStatus", preview ? "previewing" : "running", lease), lease.Stopping);

            _tree?.RefreshHistory();

            await refreshing.ConfigureAwait(true);

            if (_results.Stopped)
            {
                // What is shown is what was shown, so it is no more current than it was: an
                // edit made since still dates it, and this line replaces the one that said so.
                Text("ResultsStatus", _results.Status
                    + (!_resultsShown && _results.Rows.Count > 0 ? Dated : string.Empty));
                _status.Text = _results.Status;

                // A run that had finished before the stop was heard stored its result, and
                // the project tab should not go on describing the folder before it.
                if (_results.RunStoredBeforeStop)
                {
                    _read.Remove("Project");
                    RefreshRunPlot();
                }

                return;
            }

            Text("ResultsStatus", _results.Status);
            _resultsShown = true;

            if (!preview)
            {
                _read.Remove("Project");
                RefreshRunPlot();
            }
        }
        catch (Exception refused)
        {
            Text("ResultsStatus", "Could not run this model: " + Reason(refused));
        }
        finally
        {
            // GRD-5's taint, where it cannot be missed rather than in a line somebody may have
            // scrolled past.
            taint.IsVisible = _results.Tainted;
            HeardTooLate(_results.Stopped);
            lease.Dispose();
            ReadIfUnread();
        }
    }

    /// <summary>
    /// Takes down the line saying a stop is on its way, where the run ended without hearing it.
    /// </summary>
    /// <param name="stopped">Whether the run did end by being stopped.</param>
    /// <remarks>
    /// Stop is heard between pieces of work, so one pressed during the last piece arrives
    /// after there is anything left to stop: the run ends as it would have and its panel says
    /// what it found. The line under the viewport would go on saying "stopping" for good.
    /// Called before the lease is given back, while the gate still knows a stop was asked for.
    /// </remarks>
    private void HeardTooLate(bool stopped)
    {
        if (_gate.StopRequested && !stopped)
        {
            _status.Text = "the run ended before the stop could be heard - its panel says what it found";
        }
    }

    /// <summary>Puts back what a panel said before Stop, where what was asked for has nothing to say on that line.</summary>
    /// <param name="line">The panel's line.</param>
    /// <param name="was">What it said.</param>
    private void TakeBackStopping(string line, string? was)
    {
        if (_gate.StoppingStatus is { } stopping && this.FindControl<TextBlock>(line)!.Text == stopping)
        {
            Text(line, was ?? string.Empty);
        }
    }

    /// <summary>Walks the path and reads the regime at each step.</summary>
    /// <remarks>
    /// It flies the model, so it runs in the background for the reason a run does, and Stop
    /// ends it as it ends a run: the profile shown before stays, and the line says so.
    /// </remarks>
    private async Task RegimeAsync()
    {
        if (_regime is null || _session is null)
        {
            return;
        }

        using var lease = _gate.TryBegin(HeavyRun.Regime);

        if (lease is null)
        {
            return;
        }

        Text("RegimeStatus", "walking the path...");

        try
        {
            var refreshing = _regime.RefreshAsync(
                Doing("RegimeStatus", "walking the path", lease), lease.Stopping);

            _tree?.RefreshHistory();

            await refreshing.ConfigureAwait(true);

            if (_regime.Stopped)
            {
                Text("RegimeStatus", _regime.Status
                    + (!_regimeShown && _regime.Samples.Count > 0 ? Dated : string.Empty));
                _status.Text = _regime.Status;

                return;
            }

            Text("RegimeStatus", _regime.Status);
            this.FindControl<TextBlock>("ExcursionHeading")!.IsVisible = _regime.Excursions.Count > 0;
            this.FindControl<ScrollViewer>("RegimeTable")!.IsVisible = _regime.Samples.Count > 0;
            _regimeShown = true;
        }
        catch (Exception refused)
        {
            Text("RegimeStatus", "Could not walk this model: " + Reason(refused));
        }
        finally
        {
            HeardTooLate(_regime.Stopped);
            lease.Dispose();
        }
    }

    /// <summary>
    /// Shows what a run in a panel says it is doing, on that panel's status line.
    /// </summary>
    /// <param name="status">The panel's status line.</param>
    /// <param name="verb">What the panel is doing, to lead the line with.</param>
    /// <param name="lease">The run, so a line arriving after it has ended is dropped.</param>
    /// <returns>A listener the run may call from its own thread.</returns>
    /// <remarks>
    /// Posted to this thread, and dropped once the run has ended or been asked to stop: a
    /// line queued behind the run's own ending would otherwise overwrite the result's status
    /// with "measuring the last figure", and one arriving after Stop would overwrite the line
    /// saying what Stop is waiting for.
    /// </remarks>
    private Action<string> Doing(string status, string verb, RunLease lease) =>
        line => Dispatcher.UIThread.Post(() =>
        {
            if (!lease.Ended && !_gate.StopRequested)
            {
                Text(status, verb + " · " + line.Trim());
            }
        });

    /// <summary>Reads one of the cheap panels: the timeline, the project or the extensions.</summary>
    /// <param name="panel">The tab's header.</param>
    /// <remarks>
    /// On the UI thread, because each is a read of files rather than a run: the timeline is a
    /// validation, the project a walk of the folder, the extensions a listing.
    /// </remarks>
    private void Read(string panel)
    {
        try
        {
            switch (panel)
            {
                case "Sequence" when _sequence is not null:
                    _sequence.Refresh();
                    Text("SequenceStatus", _sequence.Status);
                    break;

                case "Project" when _project is not null:
                    _project.Refresh();
                    Text("ProjectStatus", _project.Status);
                    break;

                case "Results" when _runPlot is not null:
                    RefreshRunPlot();
                    break;

                case "Scan" when _scan is not null:
                    TakeScanBoxes();
                    _scan.Refresh();
                    break;

                case "Extensions" when _extensions is not null:
                    _extensions.Refresh();
                    Text("ExtensionStatus", _extensions.Status);
                    Text("ExtensionInterpreter", _extensions.Interpreter);
                    break;

                default:
                    return;
            }

            _read.Add(panel);
        }
        catch (Exception refused)
        {
            Text(panel switch
            {
                "Sequence" => "SequenceStatus",
                "Project" => "ProjectStatus",
                "Results" => "ResultsStatus",
                "Scan" => "ScanStatus",
                _ => "ExtensionStatus",
            }, "Could not read this: " + Reason(refused));
        }

        _tree?.RefreshHistory();
    }

    /// <summary>Reads the panel just opened, if it has not been read since the model changed.</summary>
    private void ReadIfUnread()
    {
        if (this.FindControl<TabControl>("Panels")!.SelectedItem is TabItem { Header: string panel }
            && !_read.Contains(panel))
        {
            Read(panel);
        }
    }

    /// <summary>What a panel's line gains when its figures are of the model before an edit.</summary>
    private const string Dated = " - the model has been edited since, so these are of the model "
        + "before the edit; run again for the one in the tree";

    /// <summary>Forgets the panels an edit can change, and re-reads the one on screen.</summary>
    /// <remarks>
    /// Results and the regime are not re-run - each is the length of a run - so what they show
    /// is marked as of the model before the edit instead, where the figures are read. A panel
    /// that kept its status after an edit would present the figures of the previous model as
    /// those of the one in the tree beside it.
    /// </remarks>
    private void Changed()
    {
        _read.Remove("Sequence");
        _read.Remove("Project");
        _read.Remove("Results");
        _read.Remove("Scan");
        ReadIfUnread();

        if (_resultsShown && _results is not null)
        {
            _resultsShown = false;
            Text("ResultsStatus", _results.Status + Dated);
        }

        if (_regimeShown && _regime is not null)
        {
            _regimeShown = false;
            Text("RegimeStatus", _regime.Status + Dated);
        }

        // What a run costs is of the model it was worked out for, and is quick to ask again, as an extension is to try.
        Text("ResultsCostSays", string.Empty);

        if (_gate.Running != HeavyRun.Project)
        {
            SayTried(string.Empty);
        }

        _compare.Edited();

        if (_compare.IsDated && _gate.Running != HeavyRun.Compare)
        {
            SayCompared(_compare.Status);
        }

        DateSurface();
    }

    private readonly DoubleClicks _clicks = new();

    private void OnViewportPressed(object? sender, PointerPressedEventArgs e)
    {
        _clicks.Press();

        if (_view is not { } view)
        {
            return;
        }

        var point = e.GetCurrentPoint(_host);
        var buttons = point.Properties;

        // Which button and key mean what is ViewportGestures' decision, where it is tested.
        _drag = ViewportGestures.DragFor(
            buttons.IsRightButtonPressed,
            buttons.IsMiddleButtonPressed,
            e.KeyModifiers.HasFlag(KeyModifiers.Shift),
            e.KeyModifiers.HasFlag(KeyModifiers.Control) || e.KeyModifiers.HasFlag(KeyModifiers.Meta),
            _zoomBox.IsChecked == true);

        _dragStart = point.Position;
        _dragFrom = point.Position;
        _dragging = false;

        // A turn is about what the cursor is on when it begins, and stays about it for the
        // whole drag: found once here, since the point is the model's and does not move.
        var (clipX, clipY) = ViewportGestures.Clip(
            point.Position.X, point.Position.Y, _host.Bounds.Width, _host.Bounds.Height);

        // Its handles before the metal, which one may stand in front of.
        var handle = HandleAt(point.Position);

        // While a distance is measured nothing is taken hold of, so a click meant for an edge cannot move the electrode.
        var placed = !_measure.Active && OnPlace(point.Position);

        _drag = ViewportGestures.On(_drag, Moving || placed, placed || (Moving && !_measure.Active && (handle is not null || OnSelected(clipX, clipY, point.Position))));

        if (_drag == ViewportDrag.Electrode && _trial.Row is { } trying)
        {
            // One thing is tried at a time. The value goes back, as it does when the move makes the rows again.
            if (_editing is { } box && ReferenceEquals(box.DataContext, trying))
            {
                box.Text = trying.Shown;
            }

            LeaveTrial();
        }

        _pivot = _drag == ViewportDrag.Turn ? view.Pick(clipX, clipY)?.PointMm : null;
        _placing = _drag == ViewportDrag.Electrode && placed;
        _placeHandle = _placing ? PlaceHandleAt(point.Position) : null;
        _handle = _drag == ViewportDrag.Electrode && !placed ? handle : null;

        if (_handle?.Corner is { Adds: false } corner)
        {
            // The one in hand is the one marked, and the one the boxes are of.
            _editor?.Choose(corner.Number);
            ShowCornerForm();
        }

        _grabbed = _drag == ViewportDrag.Electrode && !placed && _handle is null ? view.Pick(clipX, clipY)?.PointMm : null;

        e.Pointer.Capture(_host);
        e.Handled = true;
    }

    private void OnViewportMoved(object? sender, PointerEventArgs e)
    {
        var at = e.GetPosition(_host);

        if (_dragFrom is not { } from || _view is not { } view)
        {
            _host.Cursor = _measure.Active ? Aim : HandleAt(at) is null && !OnPlace(at) ? null : OverHandle;
            ReadAt(at);
            return;
        }

        var width = Math.Max(1.0, _host.Bounds.Width);
        var height = Math.Max(1.0, _host.Bounds.Height);

        // A hand is not quite still during a click, and a click must not turn the picture.
        if (!_dragging && ViewportGestures.IsClick(_dragStart.X, _dragStart.Y, at.X, at.Y))
        {
            return;
        }

        _dragging = true;
        _clicks.Drag();

        switch (_drag)
        {
            case ViewportDrag.Move:
                // Clip space runs two units across the viewport, and up where the screen runs down.
                view.PanBy(2.0 * (at.X - from.X) / width, -2.0 * (at.Y - from.Y) / height);
                break;

            case ViewportDrag.ZoomBox:
                ShowBand(at);
                break;

            case ViewportDrag.Electrode:
                DragElectrode(at);
                break;

            default:
                var (azimuth, elevation) = ViewportGestures.TurnFor(at.X - from.X, at.Y - from.Y);

                view.Orbit(azimuth, elevation, _pivot);
                break;
        }

        _dragFrom = at;
    }

    private void OnViewportReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (_dragFrom is not null && _drag == ViewportDrag.ZoomBox && _view is { } view)
        {
            var at = e.GetPosition(_host);

            if (ViewportGestures.IsBox(_dragStart.X, _dragStart.Y, at.X, at.Y))
            {
                var (x0, y0) = ViewportGestures.Clip(
                    _dragStart.X, _dragStart.Y, _host.Bounds.Width, _host.Bounds.Height);
                var (x1, y1) = ViewportGestures.Clip(at.X, at.Y, _host.Bounds.Width, _host.Bounds.Height);

                view.ZoomTo(x0, y0, x1, y1);
            }

            // One box for each press of the button, so the next drag turns the picture again.
            _zoomBox.IsChecked = false;
        }
        else if (_dragFrom is not null && _drag == ViewportDrag.Electrode)
        {
            // A click on the mark selected goes on to another that is there too, which could not be got at otherwise.
            if (_placing && !_dragging && _view?.MarkAt(_dragStart.X, _dragStart.Y, _places?.Selected) is { } next)
            {
                _places?.Click(next);
            }

            if (!_dragging && _handle?.Corner is { } corner)
            {
                ChooseCorner(corner.Number);
            }

            DropElectrode(moved: _dragging);
        }
        else if (_dragFrom is not null && _drag == ViewportDrag.Turn && !_dragging && _view is { } clicked)
        {
            if (_measure.Active)
            {
                _measure.Click(MeasuredAt(_dragStart));
                ShowMeasure();
                EndDrag();
                e.Pointer.Capture(null);
                return;
            }

            var (x, y) = ViewportGestures.Clip(
                _dragStart.X, _dragStart.Y, _host.Bounds.Width, _host.Bounds.Height);

            // One thing at a time. A mark is a few lines, so where the pointer is on one it is what was meant.
            // So is a flight, and its card goes on to the electrode, which a wide beam may cover.
            var mark = clicked.MarkAt(_dragStart.X, _dragStart.Y);
            var electrode = mark is null ? clicked.ElectrodeAt(x, y) : null;
            var ion = mark is null && !Moving ? clicked.FlightAt(_dragStart.X, _dragStart.Y) : null;

            _places?.Click(mark);
            _flight.Click(ion, electrode, mark is not null);
            _electrodes.Click(ion is null ? electrode : null);
        }

        EndDrag();
        e.Pointer.Capture(null);
    }

    private void EndDrag()
    {
        _dragFrom = null;
        _pivot = null;

        // Taken from the window before it was let go: the electrode stays where it was.
        if (Dragged)
        {
            DropElectrode(moved: false);
        }

        if (_band is { } band)
        {
            _host.Children.Remove(band);
            _band = null;
        }
    }

    /// <summary>Draws the rectangle being dragged out, from where the drag began to the cursor.</summary>
    private void ShowBand(Avalonia.Point at)
    {
        if (_band is null)
        {
            // Over the picture and taking no input, as the scale is.
            _band = new Border
            {
                BorderBrush = new SolidColorBrush(Color.FromRgb(0x20, 0x60, 0xC0)),
                BorderThickness = new Avalonia.Thickness(1.5),
                Background = new SolidColorBrush(Color.FromArgb(0x28, 0x20, 0x60, 0xC0)),
                HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Left,
                VerticalAlignment = Avalonia.Layout.VerticalAlignment.Top,
                IsHitTestVisible = false,
            };

            _host.Children.Add(_band);
        }

        _band.Margin = new Avalonia.Thickness(Math.Min(_dragStart.X, at.X), Math.Min(_dragStart.Y, at.Y), 0.0, 0.0);
        _band.Width = Math.Abs(at.X - _dragStart.X);
        _band.Height = Math.Abs(at.Y - _dragStart.Y);
    }

    /// <summary>
    /// A double click on the instrument brings that spot to the middle and enlarges it; on the
    /// background it fits the whole instrument again.
    /// </summary>
    private void OnViewportDoubleTapped(object? sender, TappedEventArgs e)
    {
        if (_view is not { } view || !_clicks.Possible || _measure.Active)
        {
            return;
        }

        var at = e.GetPosition(_host);
        var (clipX, clipY) = ViewportGestures.Clip(at.X, at.Y, _host.Bounds.Width, _host.Bounds.Height);

        if (view.Pick(clipX, clipY) is { OnSurface: true })
        {
            view.CenterOn(clipX, clipY, ViewportGestures.DoubleClickZoom);
        }
        else
        {
            view.Fit(view.View);
        }
    }

    /// <summary>Connects the cut button and its bar.</summary>
    private void WireCut()
    {
        var open = this.FindControl<ToggleButton>("CutOpen")!;
        var plane = this.FindControl<ComboBox>("CutPlane")!;
        var offset = this.FindControl<Slider>("CutOffset")!;

        plane.ItemsSource = CutControl.Planes;

        open.IsCheckedChanged += (_, _) =>
        {
            _cut.Open(open.IsChecked == true);
            _ = _cutting.RequestAsync();
        };

        plane.SelectionChanged += (_, _) =>
        {
            if (!_fillingCut && plane.SelectedItem is string chosen)
            {
                _cut.Choose(chosen);
                _ = _cutting.RequestAsync();
            }
        };

        offset.ValueChanged += (_, e) =>
        {
            if (!_fillingCut)
            {
                _cut.Move(e.NewValue);
                _ = _cutting.RequestAsync();
            }
        };

        this.FindControl<Button>("CutOtherSide")!.Click += (_, _) =>
        {
            _cut.TurnRound();
            _ = _cutting.RequestAsync();
        };

        var first = this.FindControl<Slider>("CutFirstTilt")!;
        var second = this.FindControl<Slider>("CutSecondTilt")!;

        foreach (var (tilt, lean) in new (Slider, Action<double>)[] { (first, _cut.LeanFirst), (second, _cut.LeanSecond) })
        {
            (tilt.Minimum, tilt.Maximum) = (-CutTilt.Most, CutTilt.Most);

            tilt.ValueChanged += (_, e) =>
            {
                if (!_fillingCut)
                {
                    lean(e.NewValue);
                    _ = _cutting.RequestAsync();
                }
            };
        }

        this.FindControl<Button>("CutStraighten")!.Click += (_, _) =>
        {
            _cut.Lean(default);
            _ = _cutting.RequestAsync();
        };

        this.FindControl<Button>("CutFace")!.Click += (_, _) =>
        {
            if (_drawn is { } scene)
            {
                _cut.Face(Matrix(scene));
                _ = _cutting.RequestAsync();
            }
        };

        var strength = this.FindControl<ToggleButton>("CutStrength")!;

        strength.IsCheckedChanged += (_, _) =>
        {
            if (!_fillingCut)
            {
                _cut.ColorByStrength(strength.IsChecked == true);
                _ = _cutting.RequestAsync();
            }
        };
    }

    /// <summary>Asks again for a cut that was asked for while another picture was being made.</summary>
    private void CutIfOwed()
    {
        if (_cut.Owed)
        {
            _ = _cutting.RequestAsync();
        }
    }

    /// <summary>Makes the cut now asked for and draws it.</summary>
    /// <remarks>In the background and one at a time, so a slider being dragged is followed and never queued.</remarks>
    private async Task CutOnceAsync()
    {
        // The scene last handed to the view, which draws it at its next frame: the view's own is
        // the one before it until then. During a drag that is the drag's, not the last redraw's.
        if (_view is not { } view || (_dragged.Scene ?? _drawn) is not { } scene)
        {
            return;
        }

        ViewportCut? cut;
        var asked = _cut.Asked;

        try
        {
            cut = await Task.Run(_cut.Making(scene, Matrix(scene))).ConfigureAwait(true);
        }
        catch (Exception refused)
        {
            _status.Text = "Could not cut this model: " + Reason(refused);
            return;
        }

        // Of a scene that is no longer the one drawn. Whatever was asked for is still owed, and
        // what replaced it asks again: a redraw as it ends, a drag as it shows a picture or takes it back.
        if (!ReferenceEquals(view, _view) || !ReferenceEquals(_dragged.Scene ?? _drawn, scene))
        {
            return;
        }

        _cut.Show(cut, asked);
        view.Cut = _cut.Cut;
        ShowCut();
        ShowLegend(scene);
    }

    /// <summary>The matrix the picture is drawn with now, or will be where nothing is drawn yet.</summary>
    /// <param name="scene">The scene to be drawn.</param>
    private double[] Matrix(ViewportOutcome scene) =>
        (_view is { Bounds: { Width: > 0.0, Height: > 0.0 } bounds } view ? view.CurrentMatrix(bounds.Width / bounds.Height) : null)
            ?? new ViewportCamera(scene, _angles).Matrix(1.0);

    /// <summary>Fills in the bar from the cut now drawn.</summary>
    private void ShowCut()
    {
        this.FindControl<DockPanel>("CutBar")!.IsVisible = _cut.Cut is not null;

        if (_cut.Cut is not { } cut)
        {
            return;
        }

        _fillingCut = true;

        try
        {
            var slider = this.FindControl<Slider>("CutOffset")!;

            slider.Minimum = cut.LowestOffsetMm;
            slider.Maximum = cut.HighestOffsetMm;
            slider.SmallChange = (cut.HighestOffsetMm - cut.LowestOffsetMm) / 200.0;
            slider.LargeChange = (cut.HighestOffsetMm - cut.LowestOffsetMm) / 20.0;

            // Left where the hand has it while more moves are owed, or it would jump back.
            if (_cut.OffsetMm is null)
            {
                slider.Value = cut.OffsetMm;
            }

            // What is asked for and not what is drawn, or a slider under the hand would jump back.
            this.FindControl<Slider>("CutFirstTilt")!.Value = _cut.Tilt.First;
            this.FindControl<Slider>("CutSecondTilt")!.Value = _cut.Tilt.Second;
            this.FindControl<TextBlock>("CutFirstTiltText")!.Text = _cut.FirstTiltText;
            this.FindControl<TextBlock>("CutSecondTiltText")!.Text = _cut.SecondTiltText;

            this.FindControl<ComboBox>("CutPlane")!.SelectedItem = cut.Plane;
            this.FindControl<ToggleButton>("CutStrength")!.IsChecked = _cut.ByStrength;
            this.FindControl<TextBlock>("CutText")!.Text = _cut.Text;

            var warned = this.FindControl<TextBlock>("CutWarned")!;
            warned.Text = _cut.Warned;
            ToolTip.SetTip(warned, _cut.WarnedInFull);
        }
        finally
        {
            _fillingCut = false;
        }
    }

    /// <summary>Shows the electrode clicked and what is hidden, over the picture's corner.</summary>
    /// <remarks>What they say is <see cref="ElectrodeSelection"/>'s; this only puts it on the screen.</remarks>
    private void ShowElectrode()
    {
        var selected = _electrodes.Selected;

        if (selected is not null)
        {
            // One made by adding it is selected when it is drawn, whatever was before.
            _places?.Click(null);
        }

        if (_view is { } view && !ReferenceEquals(view.HiddenElectrodes, _electrodes.Hidden))
        {
            view.HiddenElectrodes = _electrodes.Hidden;
        }

        // Marked in the picture as well as named on the card: the others fade and a box goes round it.
        if (_view is { } shown && !Equals(shown.SelectedElectrode, selected))
        {
            shown.SelectedElectrode = selected;
        }

        this.FindControl<Border>("ElectrodeCard")!.IsVisible = selected is not null || _electrodes.HiddenText is not null;
        this.FindControl<StackPanel>("ElectrodeDetails")!.IsVisible = selected is not null;
        Text("ElectrodeName", selected?.Name ?? string.Empty);
        Text("ElectrodeHolds", selected is null ? string.Empty : string.Join(Environment.NewLine, selected.Lines()));

        var group = this.FindControl<Button>("HideElectrodeGroup")!;
        group.Content = _electrodes.GroupText;
        group.IsVisible = _electrodes.GroupText is not null;

        this.FindControl<DockPanel>("ElectrodesHidden")!.IsVisible = _electrodes.HiddenText is not null;
        Text("HiddenElectrodes", _electrodes.HiddenText ?? string.Empty);
        SelectForEditing();
        ShowPlaceCard();
        ShowFlight();
    }

    /// <summary>Hides the panels either side of the picture, or puts them back.</summary>
    private void GiveThePictureTheWindow(bool whole)
    {
        var columns = this.FindControl<Grid>("Workspace")!.ColumnDefinitions;

        if (whole && _panelWidths is null)
        {
            _panelWidths = [.. columns.Select(column => column.Width)];

            // The picture's column is the middle one; the panels and their splitters go to nothing.
            for (var column = 0; column < columns.Count; column++)
            {
                if (column != 2)
                {
                    columns[column].Width = new GridLength(0.0);
                }
            }
        }
        else if (!whole && _panelWidths is { } widths)
        {
            for (var column = 0; column < columns.Count && column < widths.Length; column++)
            {
                columns[column].Width = widths[column];
            }

            _panelWidths = null;
        }
    }

    private void OnViewportWheel(object? sender, PointerWheelEventArgs e)
    {
        if (_view is not { } view)
        {
            return;
        }

        var at = e.GetPosition(_host);
        var width = Math.Max(1.0, _host.Bounds.Width);
        var height = Math.Max(1.0, _host.Bounds.Height);

        view.ZoomAbout(
            Math.Pow(1.15, e.Delta.Y),
            (2.0 * at.X / width) - 1.0,
            1.0 - (2.0 * at.Y / height));

        e.Handled = true;
    }

    /// <summary>Says what the setting being typed into means, under the list.</summary>
    private void OnValueEntered(object? sender, RoutedEventArgs e)
    {
        if (e.Source is TextBox { DataContext: ParameterRow row } box)
        {
            ShowSlider(box);
            this.FindControl<TextBlock>("SettingHelpText")!.Text = row.About + (_tree?.Hint(row) is { Length: > 0 } hint ? "\n" + hint : string.Empty);
            this.FindControl<Border>("SettingHelp")!.IsVisible = true;
        }
        else if (e.Source is ComboBox { DataContext: ParameterRow chosen })
        {
            ShowSlider(null);
            this.FindControl<TextBlock>("SettingHelpText")!.Text = chosen.About;
            this.FindControl<Border>("SettingHelp")!.IsVisible = true;
        }
    }

    /// <summary>A word chosen from a row's list, once the list has closed.</summary>
    /// <remarks>
    /// Later rather than at once: the edit makes the rows again, and the list chosen from is in one of them. A row being
    /// filled in reports a choice too, which by then is the one the row holds.
    /// </remarks>
    private void OnWordChosen(object? sender, SelectionChangedEventArgs e)
    {
        if (e.Source is not ComboBox { DataContext: ParameterRow row } list)
        {
            return;
        }

        Dispatcher.UIThread.Post(() =>
        {
            if (_tree is null || !_tree.Parameters.Contains(row) || !ReferenceEquals(list.DataContext, row))
            {
                return;
            }

            if (_gate.Busy)
            {
                list.SelectedIndex = row.ChoiceIndex;
                return;
            }

            Committed(_tree.Choose(row, list.SelectedIndex), () => list.SelectedIndex = row.ChoiceIndex);
        });
    }

    private void Items(string name, System.Collections.IEnumerable items) =>
        this.FindControl<ItemsControl>(name)!.ItemsSource = items;

    private void Text(string name, string text) =>
        this.FindControl<TextBlock>(name)!.Text = text;

    private static Shortcut ShortcutOf(KeyEventArgs e) => e.Key is < Key.A or > Key.Z ? Shortcut.None : Shortcuts.For(
        (char)('A' + (e.Key - Key.A)),
        e.KeyModifiers.HasFlag(KeyModifiers.Control),
        e.KeyModifiers.HasFlag(KeyModifiers.Meta),
        e.KeyModifiers.HasFlag(KeyModifiers.Alt),
        e.KeyModifiers.HasFlag(KeyModifiers.Shift));

    private void OnValueKey(object? sender, KeyEventArgs e)
    {
        if (e.Source is not TextBox box)
        {
            return;
        }

        if (e.Key == Key.Enter)
        {
            // A formula with a slip in it stays to be put right, until the box is left.
            Commit(box, stay: box.Text?.TrimStart().StartsWith('=') == true);

            // An edit taken rebuilds the rows, and the box typed in goes with its row. Focus is
            // let go of rather than left with a box that is no longer there, so the next key -
            // Ctrl+Z, most likely - is the window's.
            if (box.DataContext is ParameterRow gone && _tree?.Parameters.Contains(gone) != true)
            {
                FocusManager?.ClearFocus();
            }

            e.Handled = true;
        }
        else if (e.Key == Key.Escape && box.DataContext is ParameterRow row)
        {
            // Back to what the model holds, which is what Escape means in every other box.
            box.Text = row.InBox;
            LeaveTrial();
            e.Handled = true;
        }
        else if (e.Key is Key.Up or Key.Down)
        {
            e.Handled = StepValue(box, e.Key == Key.Up ? 1 : -1);
        }
        else if (box.DataContext is ParameterRow same && box.Text == same.InBox
            && ShortcutOf(e) is var does and (Shortcut.Undo or Shortcut.Redo)
            && (does is Shortcut.Undo ? _undo : this.FindControl<Button>("RedoButton")!).IsEnabled)
        {
            // Nothing typed to take back, so it is the model's: the cursor stays in the box after a slide,
            // and the slide is what there is to undo.
            if (does is Shortcut.Undo)
            {
                Undo();
            }
            else
            {
                Redo();
            }

            GoTo(same.Name);
            e.Handled = true;
        }
    }

    private void OnValueLeft(object? sender, RoutedEventArgs e)
    {
        this.FindControl<Border>("SettingHelp")!.IsVisible = false;

        if (e.Source is TextBox box)
        {
            Commit(box);

            // Unless another box has the cursor by now.
            if (ReferenceEquals(box, _editing))
            {
                ShowSlider(null);
            }
        }
    }

    /// <summary>Puts what was typed through the tree, and redraws if it changed the model.</summary>
    /// <remarks>
    /// <para>
    /// <b>A row the tree no longer holds is ignored.</b> An edit re-reads the tree, which
    /// replaces every row, and the box that was committed with Enter then loses focus on its
    /// way out of the list - carrying the value that was just applied, against a row that
    /// still shows the old one. Committing that would write the same edit to the journal
    /// twice.
    /// </para>
    /// <para>
    /// A refused value is put back to what the model holds. Two values for one parameter,
    /// with nothing saying which is real, is what a model tree exists to prevent.
    /// </para>
    /// </remarks>
    /// <param name="box">The box.</param>
    /// <param name="stay">Whether what was typed stays in the box where it is refused.</param>
    private void Commit(TextBox box, bool stay = false)
    {
        if (_tree is null
            || _gate.Busy
            || box.DataContext is not ParameterRow row
            || !_tree.Parameters.Contains(row))
        {
            return;
        }

        Committed(_tree.Commit(row, box.Text), () => box.Text = stay ? box.Text : row.InBox);
    }

    /// <summary>What the window does once the tree has taken a value, or turned it down.</summary>
    /// <param name="became">Which.</param>
    /// <param name="putBack">Shows what the model holds again, where it was turned down.</param>
    private void Committed(ParameterEdit became, Action putBack)
    {
        switch (became)
        {
            case ParameterEdit.Unchanged:
                LeaveTrial();
                return;

            case ParameterEdit.Refused:
                putBack();
                LeaveTrial();
                ShowTree(refused: true);
                return;

            case ParameterEdit.Applied:
                // Its box has gone, and with it the event that would have taken the help away.
                this.FindControl<Border>("SettingHelp")!.IsVisible = false;
                KeptTrial();
                _current = false;
                ShowTree(refused: false);
                Changed();
                _ = _redraw.RequestAsync();
                return;
        }
    }

    /// <summary>Shows whether the model validates, and what the tree last had to say.</summary>
    /// <param name="refused">Whether the last thing asked of the tree was refused.</param>
    /// <remarks>
    /// Three states and three colors: a model that validates, a model that does not, and a
    /// request that was turned down while the model stayed as it was. The last two read
    /// differently on purpose - one is about the document, the other is about what was just
    /// typed, and a person should not have to read the sentence to know which.
    /// </remarks>
    private void ShowTree(bool refused)
    {
        if (_tree is null)
        {
            return;
        }

        _validation.Text = _tree.Status;
        this.FindControl<TextBlock>("ParameterCount")!.Text = _tree.ListedText;
        this.FindControl<CheckBox>("ShowCalculated")!.IsChecked = _tree.ShowCalculated;

        (_validationBar.Background, _validation.Foreground) = (refused, _tree.Valid) switch
        {
            (true, _) => (Brush("#4A3B12"), Brush("#F0DFA8")),
            (false, false) => (Brush("#5A1F1F"), Brush("#F2D0D0")),
            _ => (Brush("#242424"), Brush("#C8C8C8")),
        };

        FollowText();
        ShowNamedList(_kinds);
        ShowNamedList(_planes);
        ShowNamedList(_magnets);
        ShowRecorded();
        ShowGasFiles();
        ShowNewSetting();
        UpdateControls();
    }

    /// <summary>Shows what follows from an edit that a view model made.</summary>
    private void Edited()
    {
        _current = false;
        _tree?.Refresh();
        ShowTree(refused: false);
        Changed();
        _ = _redraw.RequestAsync();
    }

    private static SolidColorBrush Brush(string hex) => new(Color.Parse(hex));

    /// <summary>What went wrong, as AGT-3 already phrased it where it can.</summary>
    /// <remarks>
    /// An <see cref="EinzelException"/> is a recovery instruction - what is wrong and what to
    /// do about it - so the window shows that rather than writing its own.
    /// </remarks>
    private static string Reason(Exception error) => Presentation.Words.Refusal(error);

    private string? _statusTip;

    /// <summary>What is wrong with a result, ready to append to a status line, with the rest in its tip.</summary>
    /// <remarks>
    /// GRD-2 reaches the window or it does not hold: a warning that survives the engine and the
    /// command layer and then stops at the surface a person reads has been dropped.
    /// </remarks>
    private string Worst(IReadOnlyList<ValidityWarning> warnings)
    {
        var said = WarningNote.Worst(warnings);

        _statusTip = WarningNote.InFull(warnings);

        return said.Length > 0 ? "   ·   " + said : string.Empty;
    }
}
