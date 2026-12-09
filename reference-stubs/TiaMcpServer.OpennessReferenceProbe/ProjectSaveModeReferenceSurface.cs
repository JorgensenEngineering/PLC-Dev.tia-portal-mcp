using System;
using Siemens.Engineering;
using Siemens.Engineering.Library;

namespace TiaMcpServer.OpennessReferenceProbe
{
    // Compile-only signature checks for the V21.1 save surface. This method is never called.
    internal static class ProjectSaveModeReferenceSurface
    {
        private static ProjectSaveMode[] Saves(Project project, UserGlobalLibrary library)
        {
            Action<ProjectSaveMode> saveProject = project.Save;
            Action<ProjectSaveMode> saveLibrary = library.Save;
            // SaveAsNewVersion is used only behind save_project's explicit opt-in (ADR-0031).
            return new[] { ProjectSaveMode.None, ProjectSaveMode.SaveAsNewVersion };
        }
    }
}
