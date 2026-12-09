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

        // Management surface used by SoftwareUnitWriter (PR 3b).
        private static void Management(PlcUnitSystemGroup group, PlcUnitBase unit, PlcUnitRelation relation, MultilingualTextItem item)
        {
            PlcUnit created = group.Units.Create("Unit");
            PlcUnit found = group.Units.Find("Unit");
            created.Delete();
            unit.Name = "Renamed";
            unit.Author = "Author";
            unit.NamespacePreset = "Namespace";
            item.Text = "Comment";
            PlcUnitRelation createdRelation = unit.Relations.Create("Other", UnitRelationType.SoftwareUnit);
            PlcUnitRelation foundRelation = unit.Relations.Find("Other");
            relation.Delete();
        }
    }
}
