using System;
using Siemens.Engineering;
using Siemens.Engineering.Library;

namespace TiaMcpServer.OpennessReferenceProbe
{
    // Compile-only signature checks for the V21.1 save surface. This method is never called.
    internal static class ProjectSaveModeReferenceSurface
    {
        private static void Saves(Project project, UserGlobalLibrary library)
        {
            Action<ProjectSaveMode> saveProject = project.Save;
            Action<ProjectSaveMode> saveLibrary = library.Save;
            ProjectSaveMode none = ProjectSaveMode.None;
        }
    }
}
