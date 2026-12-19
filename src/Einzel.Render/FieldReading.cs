using Einzel.Core.Geometry;

namespace Einzel.Render;

/// <summary>What one reading of the field may count for in a picture's range of potentials.</summary>
/// <param name="pointMeters">Where it was read, in meters.</param>
/// <param name="atSeconds">The instant it was read at, in seconds.</param>
/// <param name="reading">What the field read there, in volts.</param>
/// <returns>The volts to count, or not a number to leave the reading out.</returns>
/// <remarks>
/// Asked of a caller because the answer is what the electrodes hold, which this assembly does not
/// know. Read inside metal a solved field is past anything applied, and contour levels spread over
/// that range are levels the field never reaches.
/// </remarks>
public delegate double FieldReading(in Vec3 pointMeters, double atSeconds, double reading);
