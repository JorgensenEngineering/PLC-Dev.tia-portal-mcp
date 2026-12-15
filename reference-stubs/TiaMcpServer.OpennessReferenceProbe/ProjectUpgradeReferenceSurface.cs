using System;
using System.IO;
using Siemens.Engineering;

namespace TiaMcpServer.OpennessReferenceProbe
{
    // Compile-only signature check for opening a pre-V21 project as an upgraded V21.1 copy. Never called.
    internal static class ProjectUpgradeReferenceSurface
    {
        private static Func<FileInfo, Project> OpenWithUpgrade(ProjectComposition projects)
        {
            // Used only behind open_project's explicit upgrade opt-in (ADR-0035).
            return projects.OpenWithUpgrade;
        }
    }
}
