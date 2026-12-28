using System.Globalization;
using System.Text.Json.Nodes;

using Einzel.Core.Errors;
using Einzel.Core.Model;
using Einzel.Core.Units;
using Einzel.Io;

using static Einzel.Commands.Refusal;

namespace Einzel.Commands;

/// <summary>One kind of ion a model flies.</summary>
/// <param name="Place">Which it is, from 1.</param>
/// <param name="Name">What it is called, empty for a model's only ion, which has no name.</param>
/// <param name="MassToChargeDa">Its m/z, or null where the model does not say one that can be worked out.</param>
public sealed record IonKind(int Place, string Name, double? MassToChargeDa);

/// <summary>Adds, names and removes the kinds of ion a model flies: <c>einzel ion</c>, and the window's Ions settings.</summary>
/// <remarks>
/// <para>
/// A model gives one ion as <c>ion</c> and several as <c>species</c>, and what there is one of for the first is said of each for
/// the second: its mobility, how many there are and how fast they arrive are written in other places. Adding a second kind
/// moves them onto the first, and removing all but one moves them back, so neither changes what the ions that stay do alone.
/// </para>
/// <para>
/// What each is, its m/z and the rest, is a setting (<see cref="ModelSettings"/>). A change that would leave a valid model
/// invalid is not applied, as with an electrode.
/// </para>
/// </remarks>
public static class IonCommand
{
    // Where a model of one ion says what a species says of itself, in the order they are looked for.
    private static readonly (string Species, string[] Places)[] Moved =
    [
        ("mobility", ["transport/mobility"]),
        ("population", ["source/cloud/population", "source/recorded/population"]),
        ("rate", ["source/cloud/rate"]),
    ];

    private static readonly double Dalton = Quantity.From(1.0, "Da").SiValue;

    // Written in daltons it is the number written; in another unit, or from a formula, what that comes to.
    private static double? InDaltons(SettingOutline mass)
    {
        if (mass.Value is not { } value)
        {
            return mass.ResolvedSi / Dalton;
        }

        try
        {
            return mass.Unit == "Da" ? value : Quantity.From(value, mass.Unit).SiValue / Dalton;
        }
        catch (EinzelException)
        {
            // A unit there is none of, which the model says of itself.
            return null;
        }
    }

    /// <summary>The kinds of ion a model flies, which <c>einzel outline</c> lists with their settings.</summary>
    /// <param name="modelPath">The model document.</param>
    /// <returns>Each, in order. One, with no name, where the model gives one ion.</returns>
    /// <exception cref="EinzelException">The document does not read.</exception>
    public static IReadOnlyList<IonKind> Kinds(string modelPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(modelPath);

        var document = ModelJson.Parse(File.ReadAllText(modelPath));
        var masses = OutlineCommand.Execute(modelPath).Settings
            .Where(s => s.Path.EndsWith("massToCharge", StringComparison.Ordinal)).ToDictionary(s => s.Path, InDaltons, StringComparer.Ordinal);

        double? Of(string path) => masses.GetValueOrDefault(path);

        return document.Species is { Count: > 0 } species
            ?
            [
                .. species.Select((s, i) => new IonKind(
                    i + 1,
                    s?.Name ?? string.Create(CultureInfo.InvariantCulture, $"ion {i + 1}"),
                    Of(string.Create(CultureInfo.InvariantCulture, $"species/{i}/massToCharge")))),
            ]
            : [new IonKind(1, string.Empty, Of("ion/massToCharge"))];
    }

    /// <summary>Adds a kind of ion, which is the last there is with another m/z.</summary>
    /// <param name="modelPath">The model document.</param>
    /// <param name="massToCharge">Its m/z, in daltons per charge.</param>
    /// <param name="charge">Its number of charges, or null for the same as the last.</param>
    /// <param name="name">What to call it, or null for a name none has.</param>
    /// <returns>The document as it would be, and what changed. Nothing is written.</returns>
    /// <exception cref="EinzelException">The request does not fit the model.</exception>
    public static (string Text, NamedEditOutcome Outcome) Add(string modelPath, double massToCharge, int? charge = null, string? name = null)
    {
        var edit = new Editing(modelPath);

        edit.Several();
        name ??= edit.Unused();
        edit.Free(name);

        var last = edit.Items[^1]!.AsObject();
        var made = last.DeepClone().AsObject();

        made["name"] = name;
        made["massToCharge"] = new JsonObject { ["value"] = massToCharge, ["unit"] = "Da" };

        if (charge is { } charges)
        {
            made["chargeNumber"] = charges;
        }

        edit.Say(string.Create(CultureInfo.InvariantCulture, $"added {name}, m/z {massToCharge:G6}"));

        // A mobility is one ion's. The gas gives the new one its own where the model says how large a target it is.
        if (made["mobility"] is not null)
        {
            if (edit.HasCrossSection)
            {
                made.Remove("mobility");
            }
            else
            {
                edit.Say($"its mobility is {(string?)last["name"]}'s until it is given its own");
            }
        }

        edit.Items.Add((JsonNode)made);

        return edit.Finish("add", name);
    }

    /// <summary>Gives a kind of ion another name, which its results are reported by.</summary>
    /// <param name="modelPath">The model document.</param>
    /// <param name="ion">Which, by name or by number from 1.</param>
    /// <param name="name">The new name.</param>
    /// <returns>The document as it would be, and what changed. Nothing is written.</returns>
    /// <exception cref="EinzelException">There is no such ion, or another has the name.</exception>
    public static (string Text, NamedEditOutcome Outcome) Rename(string modelPath, string ion, string name) =>
        new Editing(modelPath).Rename(ion, name);

    /// <summary>Removes a kind of ion. One left alone is the model's ion again.</summary>
    /// <param name="modelPath">The model document.</param>
    /// <param name="ion">Which, by name or by number from 1.</param>
    /// <returns>The document as it would be, and what changed. Nothing is written.</returns>
    /// <exception cref="EinzelException">There is no such ion, or it is the only one.</exception>
    public static (string Text, NamedEditOutcome Outcome) Remove(string modelPath, string ion)
    {
        var edit = new Editing(modelPath);
        var name = edit.TakeOut(ion);

        edit.OneAlone();

        return edit.Finish("remove", name);
    }

    private sealed class Editing(string modelPath) : NamedListEditing(modelPath, "ion", "an", "an ion's results are reported by its name")
    {
        private JsonArray? _kinds;

        /// <summary>The kinds of ion, none where the model gives one ion.</summary>
        public override JsonArray Items => _kinds ??= Root["species"] as JsonArray ?? [];

        public bool HasCrossSection => Root["transport"]?["gas"]?["crossSection"] is not null;

        protected override EinzelException NoneOf(string which) =>
            Refused("ion", "the model flies one kind of ion, which has no name", "add another with 'einzel ion add'");

        /// <summary>Writes a model's one ion as the first of several, with what the model says of it elsewhere.</summary>
        public void Several()
        {
            if (Items.Count > 0)
            {
                return;
            }

            var first = new JsonObject { ["name"] = "ion 1" };

            foreach (var (key, value) in Root["ion"] as JsonObject ?? [])
            {
                first[key] = value?.DeepClone();
            }

            foreach (var (key, places) in Moved)
            {
                foreach (var place in places)
                {
                    if (Take(place) is { } value)
                    {
                        first[key] = value;
                    }
                }
            }

            // A density pushes on itself as so many ions, which one ion takes from the cloud and several have to say.
            if (first["population"] is null && StepsADensity)
            {
                first["population"] = (double?)Root["source"]?["cloud"]?["ions"] ?? 1.0;
            }

            Root.Remove("ion");
            Items.Add((JsonNode)first);
            Root["species"] = Items;
            Say("the ion there was is called ion 1");
        }

        /// <summary>Writes the last of several as the model's one ion.</summary>
        public void OneAlone()
        {
            if (Items.Count != 1)
            {
                return;
            }

            var left = Items[0]!.AsObject();
            var ion = new JsonObject();

            foreach (var key in new[] { "massToCharge", "chargeNumber" })
            {
                if (left[key] is { } value)
                {
                    ion[key] = value.DeepClone();
                }
            }

            if (left["source"] is { } source)
            {
                Root["source"] = source.DeepClone();
            }

            foreach (var (key, places) in Moved)
            {
                if (left[key] is not { } value)
                {
                    continue;
                }

                var given = value.DeepClone();

                if (key == "population")
                {
                    // Several may be any number of ions each, and a packet of one kind is a whole number.
                    var ions = Math.Round((double)value);

                    if (ions > int.MaxValue)
                    {
                        throw Refused(
                            "ion",
                            string.Create(CultureInfo.InvariantCulture, $"{NameAt(0)} would be the model's one ion, and a packet of one kind is {int.MaxValue} ions at most, not {ions:R}"),
                            "give it a smaller population first, or keep two kinds");
                    }

                    given = ions;

                    // One ion with no cloud is what a model that says nothing has.
                    if (Root["source"]?["recorded"] is null && Root["source"]?["cloud"] is null)
                    {
                        if ((double)given == 1.0)
                        {
                            continue;
                        }

                        Give("source/cloud/ions", 1);
                    }
                }

                Give(places[key == "population" && Root["source"]?["recorded"] is not null ? 1 : 0], given);
            }

            Root.Remove("species");
            Root["ion"] = ion;
            Say($"{NameAt(0)} is the model's ion, and has no name");
        }

        private bool StepsADensity =>
            (Root["sequence"] as JsonArray ?? [])
                .Concat((Root["fields"] as JsonArray ?? []).SelectMany(f => new[] { f?["solve"], f?["solve3d"] }).SelectMany(s => s?["stages"] as JsonArray ?? []))
                .Select(p => (string?)p?["mode"]).Append((string?)Root["transport"]?["mode"])
                .Contains("diffusion", StringComparer.Ordinal);

        private JsonNode? Take(string place)
        {
            var steps = place.Split('/');
            var holder = steps[..^1].Aggregate((JsonNode)Root, (at, step) => at?[step]!) as JsonObject;

            if (holder?[steps[^1]] is not { } value)
            {
                return null;
            }

            holder.Remove(steps[^1]);

            return value;
        }

        private void Give(string place, JsonNode value)
        {
            var steps = place.Split('/');
            var holder = Root;

            foreach (var step in steps[..^1])
            {
                holder[step] ??= new JsonObject();
                holder = holder[step]!.AsObject();
            }

            holder[steps[^1]] = value;
        }
    }
}
