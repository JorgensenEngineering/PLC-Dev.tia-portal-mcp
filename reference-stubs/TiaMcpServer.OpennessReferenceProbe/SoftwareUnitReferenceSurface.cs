using System;
using System.Collections.Generic;
using Siemens.Engineering;
using Siemens.Engineering.SW.Units;

namespace TiaMcpServer.OpennessReferenceProbe
{
    // Compile-only signature checks for the software-unit read surface. This method is never called.
    internal static class SoftwareUnitReferenceSurface
    {
        private static void Units(PlcUnitSystemGroup group, PlcUnitBase unit, PlcUnitRelation relation, PlcSafetyUnit safetyUnit, Siemens.Engineering.SW.Blocks.PlcBlock block)
        {
            string blockNamespace = block.Namespace;
            IEnumerable<PlcUnit> standardUnits = group.Units;
            IEnumerable<PlcSafetyUnit> safetyUnits = group.SafetyUnits;
            PlcUnitBase safetyBase = safetyUnit;
            string author = unit.Author;
            string namespacePreset = unit.NamespacePreset;
            MultilingualText comment = unit.Comment;
            IEnumerable<PlcUnitRelation> relations = unit.Relations;
            string relatedObject = relation.RelatedObject;
            UnitRelationType relationType = relation.RelationType;
            UnitRelationType[] relationTypes = { UnitRelationType.SoftwareUnit, UnitRelationType.NonUnitDB, UnitRelationType.TODB };
        }
    }
}
