using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;

using Einzel.Shell.Presentation;

namespace Einzel.Shell;

/// <summary>What was typed in a row of the phases, the ions or the planes, taken when its box is left.</summary>
/// <remarks>
/// <b>Taking it makes the rows again, and the box is often left by pressing something in one of them.</b> Taken at once, the
/// button pressed was gone before it was let go of, and the box the Tab key went to was gone before it could be typed in: the
/// press did nothing, and was made again. So a press in the same list finishes first, and the cursor goes on to the box it was
/// going to. A press anywhere else finds the edit made, since a run started by one is of the model as typed.
/// </remarks>
public sealed partial class MainWindow
{
    private Func<bool>? _left;
    private ItemsControl? _pressedIn;

    /// <summary>Has a list's boxes taken as they are left.</summary>
    /// <param name="list">The list.</param>
    /// <param name="take">Takes what a box holds, and answers whether that was refused.</param>
    private void WireLeaving(ItemsControl list, Func<TextBox, bool> take)
    {
        list.AddHandler(InputElement.PointerPressedEvent, (_, _) => _pressedIn = list, RoutingStrategies.Tunnel, handledEventsToo: true);
        list.AddHandler(InputElement.LostFocusEvent, (_, e) =>
        {
            if (e.Source is not TextBox box)
            {
                return;
            }

            TakeLeft();
            _left = () => take(box);

            if (_pressedIn is null && IsPointerPressed)
            {
                TakeLeft();
            }
            else if (_pressedIn is null)
            {
                Dispatcher.UIThread.Post(() => TakeLeftAndGoOn(list));
            }
        }, RoutingStrategies.Bubble);
    }

    /// <summary>Watches for a press being let go of, wherever that is.</summary>
    private void WireLeavingRelease()
    {
        AddHandler(PointerPressedEvent, (_, _) => (IsPointerPressed, _pressedIn) = (true, null), RoutingStrategies.Tunnel, handledEventsToo: true);
        AddHandler(PointerReleasedEvent, (_, _) => LetGo(), RoutingStrategies.Tunnel, handledEventsToo: true);
        AddHandler(PointerCaptureLostEvent, (_, _) => LetGo(), RoutingStrategies.Bubble | RoutingStrategies.Direct, handledEventsToo: true);
        Deactivated += (_, _) => LetGo();
    }

    private bool IsPointerPressed { get; set; }

    // Later, so what was pressed has done its work by then.
    private void LetGo()
    {
        var list = _pressedIn;
        (IsPointerPressed, _pressedIn) = (false, null);

        if (_left is not null && list is not null)
        {
            Dispatcher.UIThread.Post(() => TakeLeftAndGoOn(list));
        }
    }

    /// <summary>Takes what a box was left with, if there is one.</summary>
    /// <returns>Whether it was refused, which is then what the window says.</returns>
    private bool TakeLeft()
    {
        var left = _left;
        _left = null;

        return left?.Invoke() == true;
    }

    private void TakeLeftAndGoOn(ItemsControl list)
    {
        if (_left is null)
        {
            return;
        }

        var going = FocusManager?.GetFocusedElement() as Control;

        // A list open over the rows would close with them. Choosing from it takes what was left first, and so does closing it.
        if (going is ComboBox { IsDropDownOpen: true } open && list.IsVisualAncestorOf(open))
        {
            open.DropDownClosed += Closed;
            return;

            void Closed(object? sender, EventArgs e)
            {
                open.DropDownClosed -= Closed;
                Dispatcher.UIThread.Post(() => TakeLeftAndGoOn(list), DispatcherPriority.Background);
            }
        }

        var to = going is TextBox ? BoxOf(going.DataContext) : null;
        TakeLeft();

        if (to is null || (ReferenceEquals(FocusManager?.GetFocusedElement(), going) && going?.IsAttachedToVisualTree() == true))
        {
            return;
        }

        Dispatcher.UIThread.Post(
            () =>
            {
                var box = this.GetVisualDescendants().OfType<TextBox>().FirstOrDefault(b => b.IsEffectivelyVisible && to.Equals(BoxOf(b.DataContext)));
                box?.Focus();
                box?.SelectAll();
            },
            DispatcherPriority.Background);
    }

    // Which box it is, whatever it holds and however many times its row has been made again.
    private static object? BoxOf(object? row) => row switch
    {
        PhaseBox box => (box.Phase, box.Part, box.Setting),
        IonKindRow ion => ("ion", ion.Place),
        PlaneRow plane => ("plane", plane.Place),
        ParameterRow setting => setting.Name,
        _ => null,
    };
}
