# Helium off a peptide-sized molecule

`scatter.cs` flies helium atoms at a molecule of 524 Da and says how strongly it scatters them at four speeds. It is where the
power in `gas.crossSectionSpeedExponent` comes from; `docs/pressure.md`, "A cross section that falls with speed", has the table.

    dotnet run -c Release scatter.cs -- 6000            # 12-6 potential, about two minutes on eight cores
    dotnet run -c Release scatter.cs -- 6000 exp        # an exponential wall
    dotnet run -c Release scatter.cs -- 40000 atom      # the check: one atom against the tabulated collision integral

The molecule is a stand-in, not a peptide: atoms of the right masses and sizes on a compact chain, held by springs. Read how the
areas fall with speed, which it is for, and not the areas themselves, which go with how tightly it is folded.
