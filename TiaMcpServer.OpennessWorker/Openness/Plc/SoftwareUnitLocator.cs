using Siemens.Engineering.SW;
using Siemens.Engineering.SW.Units;
using TiaMcpServer.Contracts.Plc;
using TiaMcpServer.Contracts.Worker;
using TiaMcpServer.OpennessWorker.Worker;

namespace TiaMcpServer.OpennessWorker.Openness.Plc;

/// <summary>One software unit of a PLC: a standard unit or the safety unit, with its kind.</summary>
internal sealed class SoftwareUnitEntry
{
    public SoftwareUnitEntry(PlcUnitBase unit, string kind)
    {
        Unit = unit;
        Kind = kind;
    }

    public PlcUnitBase Unit { get; }

    /// <summary><see cref="SoftwareUnitKinds.Standard"/> or <see cref="SoftwareUnitKinds.Safety"/>.</summary>
    public string Kind { get; }
}

/// <summary>
/// The one place that enumerates and finds a PLC's software units. Standard units come first, then
/// safety units, each in native order. Names are unique across both kinds (M3.0 probe), so a lookup
/// returns at most one unit; a second match is still refused rather than guessed. Callers keep their
/// own lenient or strict handling of discovery failures.
/// </summary>
internal static class SoftwareUnitLocator
{
    /// <summary>Every unit of <paramref name="plcSoftware"/>; empty when it exposes no unit provider.</summary>
    public static IEnumerable<SoftwareUnitEntry> Enumerate(PlcSoftware plcSoftware)
    {
        var provider = plcSoftware.GetService<PlcUnitProvider>();
        return provider is null ? Enumerable.Empty<SoftwareUnitEntry>() : Enumerate(provider);
    }

    /// <summary>Every unit behind an already obtained provider, for callers that handle <c>GetService</c> failures themselves.</summary>
    public static IEnumerable<SoftwareUnitEntry> Enumerate(PlcUnitProvider provider)
    {
        var group = provider.UnitGroup;
        foreach (PlcUnit unit in group.Units)
        {
            yield return new SoftwareUnitEntry(unit, SoftwareUnitKinds.Standard);
        }

        foreach (PlcSafetyUnit unit in group.SafetyUnits)
        {
            yield return new SoftwareUnitEntry(unit, SoftwareUnitKinds.Safety);
        }
    }

    /// <summary>The unit named <paramref name="unitName"/> (case-insensitive), of either kind.</summary>
    public static SoftwareUnitEntry Find(PlcSoftware plcSoftware, string unitName)
    {
        if (plcSoftware.GetService<PlcUnitProvider>() is null)
        {
            throw new WorkerOperationException(
                WorkerFailureCategories.TargetNotFound,
                $"PLC software '{plcSoftware.Name}' does not expose software units."
            );
        }

        var matches = Enumerate(plcSoftware)
            .Where(entry =>
                string.Equals(entry.Unit.Name, unitName, StringComparison.OrdinalIgnoreCase)
            )
            .ToList();
        if (matches.Count > 1)
        {
            throw new WorkerOperationException(
                WorkerFailureCategories.TargetAmbiguous,
                $"Software unit '{unitName}' matches {matches.Count} units in PLC software '{plcSoftware.Name}'."
            );
        }

        return matches.Count == 1
            ? matches[0]
            : throw new WorkerOperationException(
                WorkerFailureCategories.TargetNotFound,
                $"Software Unit '{unitName}' not found in PLC software '{plcSoftware.Name}'."
            );
    }
}
