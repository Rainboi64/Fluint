//
// EditorModeTransitions.cs
//
// Copyright (C) 2026 Yaman Alhalabi

using System.Linq;
using Fluint.Layer.Editor;
using Fluint.Layer.Editor.Geometry;

namespace Fluint.Editor.Base;

/// <summary>
///     Moves the editor between Object mode (whole meshes are selected) and Edit mode (the vertices, edges and
///     faces of one mesh, the active mesh, are selected), keeping the selection consistent on the way.
/// </summary>
public static class EditorModeTransitions
{
    public static bool Toggle(IEditorModeManager modes, IGeometrySystem geometry)
    {
        return modes.Mode == EditorMode.Object ? EnterEdit(modes, geometry) : ExitEdit(modes, geometry);
    }

    /// <summary>
    ///     Enters Edit mode on the active mesh. Without an active mesh it falls back to a selected mesh, then to
    ///     the first mesh in the scene.
    /// </summary>
    /// <returns><c>false</c>, and stays in Object mode, when the scene has no mesh to edit.</returns>
    public static bool EnterEdit(IEditorModeManager modes, IGeometrySystem geometry)
    {
        if (modes.Mode == EditorMode.Edit)
        {
            return geometry.ActiveMesh is not null;
        }

        geometry.ActiveMesh ??= geometry.Meshes.FirstOrDefault(m => m.Selected) ?? geometry.Meshes.FirstOrDefault();
        if (geometry.ActiveMesh is null)
        {
            return false;
        }

        // A mesh that is selected as a whole is transformed as a whole. In Edit mode only the selected
        // vertices, edges and faces of the active mesh should move, so the object selection is dropped here
        // and put back by ExitEdit.
        geometry.DeselectAllMeshes();

        modes.ToggleMode();
        return true;
    }

    public static bool ExitEdit(IEditorModeManager modes, IGeometrySystem geometry)
    {
        if (modes.Mode == EditorMode.Object)
        {
            return true;
        }

        // The other half of the rule in EnterEdit: nothing is left selected inside a mesh while whole meshes
        // are what the user is working with.
        geometry.DeselectAll();
        if (geometry.ActiveMesh is not null)
        {
            geometry.SelectMesh(geometry.ActiveMesh);
        }

        modes.ToggleMode();
        return true;
    }
}
