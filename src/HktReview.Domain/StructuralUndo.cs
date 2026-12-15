namespace HktReview.Domain;

/// <summary>
/// One right-click undo stack. <see cref="Done"/> is the patch it cancels.
/// <see cref="Undo"/> is the patch it appends. The JSON names stay on <see cref="PatchOpKind"/>.
/// </summary>
public closed record class StructuralUndo(PatchOpKind Done, PatchOpKind Undo, string Verb);

public sealed record MergeUndo() : StructuralUndo(PatchOpKind.Merge, PatchOpKind.UndoMerge, "merge");

public sealed record DeleteUndo() : StructuralUndo(PatchOpKind.Delete, PatchOpKind.UndoDelete, "delete");

public sealed record PurgeUndo() : StructuralUndo(PatchOpKind.Purge, PatchOpKind.UndoPurge, "purge");
