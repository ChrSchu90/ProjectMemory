namespace ProjectMemory.Web.Components;

using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;
using MudBlazor;
using ProjectMemory.MemoryFiles;
using ProjectMemory.Routing;
using ProjectMemory.Search;
using ProjectMemory.Tools;
using ProjectMemory.Web.Services;
using System;
using System.Collections.Generic;
using System.IO;
using System.Security;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

/// <summary>
/// Provides the private project inventory, binding administration and explicit note editor.
/// </summary>
public partial class Workspace
{
    #region Static Fields

    private static readonly DialogOptions OperationDialogOptions = new() { BackdropClick = false, CloseOnEscapeKey = false, FullWidth = true, MaxWidth = MaxWidth.Small };
    private static readonly DialogOptions ManagementDialogOptions = new() { BackdropClick = false, CloseOnEscapeKey = false, FullWidth = true, MaxWidth = MaxWidth.Large };

    #endregion

    #region Private Fields

    private readonly CancellationTokenSource _lifetime = new();
    private IReadOnlyList<ProjectAdministrationState> _projects = [];
    private IReadOnlyList<NoteTreeNode> _tree = [];
    private string[] _notePaths = [];
    private string? _noteFilter;
    private bool _showSearch;
    private bool _explorerVisible = true;
    private bool _managementVisible;
    private string _searchQuery = string.Empty;
    private MemorySearchResult? _searchPage;
    private int? _pendingSearchLine;
    private bool _pendingFind;
    private ProjectBindingDetails[] _bindings = [];
    private ProjectAdministrationState? _selected;
    private string? _loadedPath;
    private string? _loadedHash;
    private string? _loadId;
    private bool _editorStateUncertain;
    private string? _newBinding;
    private string? _error;
    private string? _message;
    private int _offset;
    private bool _ready;
    private bool _busy;
    private bool _isDarkMode = true;
    private EditorMode _editorMode;
    private bool _loadExternalImages;
    private DotNetObjectReference<Workspace>? _previewReceiver;
    private bool _projectDialogVisible;
    private ProjectAction _projectAction;
    private ProjectAdministrationState? _projectTarget;
    private string? _projectName;
    private string? _initialContext;
    private string? _confirmedProjectName;
    private bool _noteDialogVisible;
    private NoteAction _noteAction;
    private ProjectAdministrationState? _noteTarget;
    private string? _noteSourcePath;
    private string? _noteSourceHash;
    private string? _noteDestination;
    private ElementReference _editor;
    private ElementReference _dirtyStatus;
    private ElementReference _preview;
    private ElementReference _previewContent;
    private ElementReference _previewStatus;
    private IJSObjectReference? _module;

    #endregion

    #region Constructors

    #endregion

    #region Enums

    private enum EditorMode
    {
        Editor,
        Preview,
        Split
    }

    private enum ProjectAction
    {
        Create,
        Rename,
        Archive,
        Reactivate,
        Delete
    }

    private enum NoteAction
    {
        Create,
        Rename,
        Move,
        Delete
    }

    #endregion

    #region Properties

    #endregion

    #region Public Methods

    /// <inheritdoc />
    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        if (!firstRender)
        {
            await CompleteEditorNavigationAsync();
            return;
        }

        await RunBusyAsync(async () =>
        {
            _module = await JS.InvokeAsync<IJSObjectReference>("import", _lifetime.Token, "./note-editor.js");
            _previewReceiver = DotNetObjectReference.Create(this);
            await _module.InvokeVoidAsync("initialize", _lifetime.Token, _editor, _dirtyStatus, _isDarkMode, _preview, _previewContent, _previewStatus, _previewReceiver);
            _ready = true;
            await LoadProjectsAsync(0);
        });
        if (!_lifetime.IsCancellationRequested)
        {
            StateHasChanged();
        }
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        await _lifetime.CancelAsync();
        if (_module is not null)
        {
            try
            {
                await _module.DisposeAsync();
            }
            catch (JSDisconnectedException)
            {
                // The browser has already disconnected; its document owns the editor state.
            }
        }

        _previewReceiver?.Dispose();
        _lifetime.Dispose();
    }

    /// <summary>
    /// Renders a bounded snapshot of the local draft without modifying the note or the workspace selection.
    /// </summary>
    /// <param name="reference">The browser-owned, version-framed UTF-8 snapshot.</param>
    /// <param name="loadExternalImages">Whether HTTPS images have been enabled for this preview.</param>
    /// <returns>Safe rendered HTML with source-line anchors.</returns>
    [JSInvokable]
    public async Task<string> RenderPreviewAsync(IJSStreamReference reference, bool loadExternalImages)
    {
        await using var ownedReference = reference;
        var token = _lifetime.Token;
        await Admin.RequireSessionAsync(token);
        await using var stream = await reference.OpenReadStreamAsync(MemoryFileStore.MaximumBytes + 1L, token);
        var text = await WebNoteContent.ReadTransferAsync(stream, reference.Length, token);
        await Admin.RequireSessionAsync(token);
        return WebMarkdownPreview.Render(text, loadExternalImages);
    }

    #endregion

    #region Private Methods

    private Task ReloadProjectsAsync()
    {
        return RunBusyAsync(() => LoadProjectsAsync(_offset));
    }

    private Task PreviousPageAsync()
    {
        return RunBusyAsync(() => LoadProjectsAsync(Math.Max(0, _offset - WebAdminService.ProjectPageSize)));
    }

    private Task NextPageAsync()
    {
        return RunBusyAsync(() => LoadProjectsAsync(_offset + WebAdminService.ProjectPageSize));
    }

    private async Task LoadProjectsAsync(int offset)
    {
        var result = await Admin.ListProjectsAsync(offset, _lifetime.Token);
        if (!Accept(result))
            return;
        _projects = result.Data!;
        _offset = offset;
        await RefreshSelectedProjectAsync();
    }

    private async Task RefreshSelectedProjectAsync()
    {
        var previous = _selected;
        if (previous is null)
            return;

        var result = await Admin.GetProjectAsync(previous.MemoryProjectId, _lifetime.Token);
        if (!result.Ok && result.Error!.Code != ErrorCode.ProjectNotFound)
        {
            Accept(result);
            return;
        }

        // Never select a different project or discard the browser's draft during an inventory refresh.
        _selected = result.Data;
        var active = _selected is { Status: ProjectStatus.Active, DeletionPending: false };
        if (!active)
        {
            _notePaths = [];
            _tree = [];
            _searchPage = null;
            _showSearch = false;
            _pendingSearchLine = null;
            _pendingFind = false;
        }

        if (_selected is null || _selected.DeletionPending)
        {
            _bindings = [];
            _managementVisible = false;
            _error = _selected is null
                ? "The selected project no longer exists. Any retained draft can be copied before opening another project."
                : "Project deletion is pending. Any retained draft can be copied before opening another project.";
        }
        else if (!active && previous.Status == ProjectStatus.Active)
        {
            _message = "The selected project is archived. Any retained draft is available read-only.";
        }

        await _module!.InvokeVoidAsync("setProjectEditable", _lifetime.Token, _editor, active && _loadId is not null);
        if (_selected is { DeletionPending: false })
        {
            await LoadBindingsAsync();
            if (active)
            {
                await LoadNotesAsync();
            }
        }
    }

    private Task OpenProjectAsync(ProjectAdministrationState project) => RunBusyAsync(async () =>
    {
        if (!await ConfirmDiscardAsync())
            return;
        try
        {
            await SelectProjectAsync(project);
        }
        finally
        {
            await EndNavigationAsync();
        }
    });

    private async Task SelectProjectAsync(ProjectAdministrationState? project)
    {
        _loadId = null;
        _editorStateUncertain = true;
        await _module!.InvokeVoidAsync("clear", _lifetime.Token, _editor);
        _editorStateUncertain = false;
        ResetPreview();
        _loadedPath = null;
        _loadedHash = null;
        _selected = project;
        _newBinding = null;
        _bindings = [];
        _notePaths = [];
        _tree = [];
        _noteFilter = null;
        _managementVisible = false;
        _showSearch = false;
        _searchQuery = string.Empty;
        _searchPage = null;
        _pendingSearchLine = null;
        _pendingFind = false;
        if (project is null || project.DeletionPending)
            return;

        await LoadBindingsAsync();
        if (project.Status == ProjectStatus.Active)
        {
            await LoadNotesAsync();
        }
    }

    private void ShowProjectDialog(ProjectAction action)
    {
        if (!_ready || _busy || _projectDialogVisible || _noteDialogVisible || (action != ProjectAction.Create && (_selected is null || _selected.DeletionPending)))
            return;

        _error = null;
        _message = null;
        _managementVisible = false;
        _projectAction = action;
        _projectTarget = action == ProjectAction.Create ? null : _selected;
        _projectName = action == ProjectAction.Rename ? _projectTarget!.MemoryProjectName : null;
        _initialContext = null;
        _confirmedProjectName = null;
        _projectDialogVisible = true;
    }

    private void CancelProjectDialog()
    {
        if (!_busy)
        {
            _projectDialogVisible = false;
        }
    }

    private bool CanConfirmProjectAction()
    {
        if (!_ready || _busy || !_projectDialogVisible)
            return false;
        if (_projectAction == ProjectAction.Create)
            return !string.IsNullOrWhiteSpace(_projectName) && ContextId.TryParse(_initialContext, out _);
        if (_projectTarget is null || _selected is null || _selected.MemoryProjectId != _projectTarget.MemoryProjectId || _selected.DeletionPending)
            return false;

        return _projectAction switch
        {
            ProjectAction.Rename => !string.IsNullOrWhiteSpace(_projectName),
            ProjectAction.Archive => _projectTarget.Status == ProjectStatus.Active,
            ProjectAction.Reactivate => _projectTarget.Status == ProjectStatus.Archived,
            ProjectAction.Delete => string.Equals(_confirmedProjectName, _projectTarget.MemoryProjectName, StringComparison.Ordinal),
            _ => false
        };
    }

    private Task ConfirmProjectActionAsync()
    {
        if (!CanConfirmProjectAction())
            return Task.CompletedTask;

        var action = _projectAction;
        var target = _projectTarget;
        var name = _projectName;
        var context = _initialContext;
        var confirmedName = _confirmedProjectName;
        return RunBusyAsync(async () =>
        {
            // Renaming does not invalidate the loaded note or its hash. Other successful lifecycle changes reset the editor.
            var changesSelection = action != ProjectAction.Rename;
            if (changesSelection && !await ConfirmDiscardAsync())
                return;

            try
            {
                await ExecuteProjectActionAsync(action, target, name, context, confirmedName);
            }
            finally
            {
                if (changesSelection)
                {
                    await EndNavigationAsync();
                }
            }
        });
    }

    private async Task ExecuteProjectActionAsync(ProjectAction action, ProjectAdministrationState? target, string? name, string? context, string? confirmedName)
    {
        var token = _lifetime.Token;
        if (action == ProjectAction.Create)
        {
            var result = await Admin.CreateProjectAsync(name, context, token);
            if (!Accept(result))
                return;

            var project = result.Data!;
            _projectDialogVisible = false;
            await SelectProjectAsync(new ProjectAdministrationState(project.ProjectId, project.ProjectName, project.Status, false));
        }
        else if (action == ProjectAction.Delete)
        {
            var selected = target!;
            var result = await Admin.DeleteProjectAsync(selected.MemoryProjectId, confirmedName, token);
            if (!Accept(result))
            {
                if (result.Error!.Code == ErrorCode.Conflict)
                {
                    _error = "The project name no longer matches. Cancel, refresh the project list and reopen the project before deleting it.";
                }
                else if (result.Error.Code is ErrorCode.RecoveryRequired or ErrorCode.ProjectBlocked)
                {
                    // Deletion is durable, but it has not completed. Never retry or discard a draft automatically.
                    _selected = selected with { Status = ProjectStatus.Archived, DeletionPending = true };
                    _bindings = [];
                    _tree = [];
                    _projectDialogVisible = false;
                    await LoadProjectsAsync(_offset);
                    _error = "Project deletion is pending. Copy any retained draft and resolve deletion recovery before using this project again.";
                }

                return;
            }

            _projectDialogVisible = false;
            await SelectProjectAsync(null);
        }
        else
        {
            var id = target!.MemoryProjectId;
            var result = action == ProjectAction.Rename
                ? await Admin.RenameProjectAsync(id, name, token)
                : await Admin.SetProjectStatusAsync(id, action == ProjectAction.Archive ? ProjectStatus.Archived : ProjectStatus.Active, token);
            if (!Accept(result))
                return;

            var project = result.Data!;
            var snapshot = new ProjectAdministrationState(project.MemoryProjectId, project.MemoryProjectName, project.Status, false);
            _projectDialogVisible = false;
            if (action == ProjectAction.Rename)
            {
                _selected = snapshot;
            }
            else
            {
                await SelectProjectAsync(snapshot);
            }
        }

        // Inventory ordering can change on creation, rename or deletion. Refresh rather than patching a stale page.
        await LoadProjectsAsync(action == ProjectAction.Create ? 0 : _offset);
        if (_error is null && _projects.Count == 0 && _offset > 0)
        {
            await LoadProjectsAsync(Math.Max(0, _offset - WebAdminService.ProjectPageSize));
        }

        if (_error is null)
        {
            _message = action switch
            {
                ProjectAction.Create => "Project created.",
                ProjectAction.Rename => "Project renamed.",
                ProjectAction.Archive => "Project archived.",
                ProjectAction.Reactivate => "Project reactivated.",
                ProjectAction.Delete => "Project permanently deleted.",
                _ => null
            };
        }
    }

    private bool CanManageNotes()
    {
        return _ready && !_busy && _selected is { Status: ProjectStatus.Active, DeletionPending: false };
    }

    private bool CanManageLoadedNote()
    {
        return CanManageNotes() && _loadedPath is not null && _loadedHash is not null;
    }

    private bool CanMutateLoadedNote()
    {
        return CanManageLoadedNote() && _loadId is not null;
    }

    private string EditorTitle()
    {
        if (_editorStateUncertain)
            return "Editor state uncertain - copy draft and reload a note";
        if (_selected is null && _loadedPath is not null)
            return $"{_loadedPath} (retained draft)";
        return _loadedPath ?? "No note selected";
    }

    private void ShowNoteDialog(NoteAction action)
    {
        if (!CanManageNotes() || _projectDialogVisible || _noteDialogVisible || _managementVisible || (action != NoteAction.Create && !CanMutateLoadedNote()))
            return;

        _error = null;
        _message = null;
        _noteAction = action;
        _noteTarget = _selected;
        _noteSourcePath = action == NoteAction.Create ? null : _loadedPath;
        _noteSourceHash = action == NoteAction.Create ? null : _loadedHash;
        _noteDestination = action switch
        {
            NoteAction.Rename => NoteName(_noteSourcePath!),
            NoteAction.Move => NoteFolder(_noteSourcePath!),
            _ => null
        };
        _noteDialogVisible = true;
    }

    private void CancelNoteDialog()
    {
        if (!_busy)
        {
            _noteDialogVisible = false;
        }
    }

    private static string NoteFolder(string path)
    {
        var slash = path.LastIndexOf('/');
        return slash < 0 ? string.Empty : path[..slash];
    }

    private static string NoteName(string path)
    {
        return path[(path.LastIndexOf('/') + 1)..];
    }

    private static string CombineNotePath(string folder, string name)
    {
        return folder.Length == 0 ? name : $"{folder}/{name}";
    }

    private string NoteDestinationPath()
    {
        var destination = _noteDestination ?? string.Empty;
        return _noteAction switch
        {
            NoteAction.Rename => CombineNotePath(NoteFolder(_noteSourcePath!), destination),
            NoteAction.Move => CombineNotePath(destination, NoteName(_noteSourcePath!)),
            _ => destination
        };
    }

    private bool CanConfirmNoteAction()
    {
        if (!CanManageNotes() || !_noteDialogVisible || _noteTarget is null || _selected?.MemoryProjectId != _noteTarget.MemoryProjectId)
            return false;
        if (_noteAction != NoteAction.Create && (!CanMutateLoadedNote() || _loadedPath != _noteSourcePath || _loadedHash != _noteSourceHash))
            return false;
        if (_noteAction == NoteAction.Delete)
            return true;
        if (_noteAction == NoteAction.Rename && (_noteDestination is null || _noteDestination.Contains('/')))
            return false;

        var destination = NoteDestinationPath();
        return MemoryFileStore.ValidPath(destination) && !string.Equals(destination, _noteSourcePath, StringComparison.Ordinal);
    }

    private Task ConfirmNoteActionAsync()
    {
        if (!CanConfirmNoteAction())
            return Task.CompletedTask;

        var action = _noteAction;
        var id = _noteTarget!.MemoryProjectId;
        var source = _noteSourcePath;
        var hash = _noteSourceHash;
        var destination = NoteDestinationPath();
        return RunBusyAsync(async () =>
        {
            if (!await ConfirmDiscardAsync())
                return;

            try
            {
                await ExecuteNoteActionAsync(action, id, source, hash, destination);
            }
            finally
            {
                await EndNavigationAsync();
            }
        });
    }

    private async Task ExecuteNoteActionAsync(NoteAction action, Guid id, string? source, string? hash, string destination)
    {
        var token = _lifetime.Token;
        var result = action switch
        {
            NoteAction.Create => await Admin.CreateNoteAsync(id, destination, token),
            NoteAction.Rename or NoteAction.Move => await Admin.MoveNoteAsync(id, source!, destination, hash!, token),
            NoteAction.Delete => await Admin.DeleteNoteAsync(id, source!, hash!, token),
            _ => throw new InvalidOperationException("Unknown note action.")
        };
        if (!Accept(result))
        {
            if (result.Error!.Code is ErrorCode.Conflict or ErrorCode.MemoryNotFound)
            {
                _error = "The source note has changed or is no longer available. Your draft is retained. Cancel, copy any changes, reload and reconcile before retrying.";
            }

            return;
        }

        _noteDialogVisible = false;
        _message = action switch
        {
            NoteAction.Create => "Note created.",
            NoteAction.Rename => "Note renamed.",
            NoteAction.Move => "Note moved.",
            NoteAction.Delete => "Note permanently deleted.",
            _ => null
        };
        // The mutation has committed. Never leave an editor pointing at the old source path, even if refresh fails.
        _loadedPath = null;
        _loadedHash = null;
        _loadId = null;
        _editorStateUncertain = true;
        await _module!.InvokeVoidAsync("clear", token, _editor);
        _editorStateUncertain = false;
        ResetPreview();
        await LoadNotesAsync();
        if (action != NoteAction.Delete)
        {
            await LoadNoteAsync(result.Data!.Path);
        }
    }

    private Task ReloadBindingsAsync()
    {
        return RunBusyAsync(LoadBindingsAsync);
    }

    private Task ReloadNotesAsync()
    {
        return RunBusyAsync(LoadNotesAsync);
    }

    private async Task LoadBindingsAsync()
    {
        var result = await Admin.ListBindingsAsync(_selected!.MemoryProjectId, _lifetime.Token);
        _bindings = Accept(result) ? result.Data! : [];
    }

    private async Task LoadNotesAsync()
    {
        var result = await Admin.ListNotesAsync(_selected!.MemoryProjectId, _lifetime.Token);
        _notePaths = Accept(result) ? result.Data! : [];
        _tree = NoteTreeNode.Build(_notePaths, _noteFilter);
    }

    private void SetNoteFilter(string? filter)
    {
        _noteFilter = filter;
        _tree = NoteTreeNode.Build(_notePaths, _noteFilter);
    }

    private void ToggleExplorer()
    {
        _explorerVisible = !_explorerVisible;
    }

    private void SetExplorerTab(bool search)
    {
        if (_busy || (search && !CanManageNotes()))
            return;

        _showSearch = search;
    }

    private void ShowProjectManagement()
    {
        if (!_ready || _busy || _selected is null || _projectDialogVisible || _noteDialogVisible)
            return;

        _error = null;
        _message = null;
        _managementVisible = true;
    }

    private void CloseProjectManagement()
    {
        if (!_busy)
        {
            _managementVisible = false;
        }
    }

    private void DismissNotification()
    {
        _error = null;
        _message = null;
    }

    private void SetSearchQuery(string? query)
    {
        _searchQuery = query ?? string.Empty;
        _searchPage = null;
    }

    private bool CanSearchProject()
    {
        return CanManageNotes() && _showSearch && !string.IsNullOrWhiteSpace(_searchQuery) && _searchQuery.Length <= SearchRequest.MaximumPatternLength;
    }

    private Task SearchProjectAsync(int offset)
    {
        if (!CanSearchProject() || offset is < 0 or > SearchRequest.MaximumOffset)
            return Task.CompletedTask;

        var id = _selected!.MemoryProjectId;
        var query = _searchQuery;
        return RunBusyAsync(async () =>
        {
            var result = await Admin.SearchNotesAsync(id, query, offset, _lifetime.Token);
            // An input event queued before the disabled state reached the browser may have changed the query.
            if (!_showSearch || _selected?.MemoryProjectId != id || !string.Equals(_searchQuery, query, StringComparison.Ordinal))
                return;

            if (Accept(result))
            {
                _searchPage = result.Data!;
            }
        });
    }

    private Task PreviousSearchPageAsync()
    {
        return SearchProjectAsync(Math.Max(0, (_searchPage?.Offset ?? 0) - SearchRequest.DefaultPageLimit));
    }

    private Task NextSearchPageAsync()
    {
        return _searchPage is { HasMore: true } page ? SearchProjectAsync(page.Offset + page.Limit) : Task.CompletedTask;
    }

    private Task OpenSearchHitAsync(MemorySearchHit hit)
    {
        if (!CanManageNotes() || !_showSearch || _searchPage is not { } page || page.ProjectId != _selected!.MemoryProjectId || Array.IndexOf(page.Matches, hit) < 0)
            return Task.CompletedTask;

        return RunBusyAsync(async () =>
        {
            if (!await ConfirmDiscardAsync())
                return;

            try
            {
                if (!await LoadNoteAsync(hit.Path))
                    return;

                if (_editorMode == EditorMode.Preview)
                {
                    await _module!.InvokeVoidAsync("setPreviewMode", _lifetime.Token, _editor, "editor", false);
                    _editorMode = EditorMode.Editor;
                }

                _pendingSearchLine = hit.Line;
                _pendingFind = false;
            }
            finally
            {
                await EndNavigationAsync();
            }
        });
    }

    private Task ShowEditorFindAsync()
    {
        if (!CanManageLoadedNote())
            return Task.CompletedTask;

        return RunBusyAsync(async () =>
        {
            if (_editorMode == EditorMode.Preview)
            {
                await _module!.InvokeVoidAsync("setPreviewMode", _lifetime.Token, _editor, "editor", _loadExternalImages);
                _editorMode = EditorMode.Editor;
            }

            _pendingFind = true;
            _pendingSearchLine = null;
        });
    }

    private async Task CompleteEditorNavigationAsync()
    {
        var line = _pendingSearchLine;
        var find = _pendingFind;
        _pendingSearchLine = null;
        _pendingFind = false;
        if ((line is null && !find) || _lifetime.IsCancellationRequested || _module is null || _loadedPath is null)
            return;

        try
        {
            // The editor must be visible before Monaco lays out and receives focus.
            if (line.HasValue)
            {
                await _module.InvokeVoidAsync("revealLine", _lifetime.Token, _editor, line.Value);
            }
            else
            {
                await _module.InvokeVoidAsync("showFind", _lifetime.Token, _editor);
            }
        }
        catch (OperationCanceledException) when (_lifetime.IsCancellationRequested)
        {
            // Component disposal cancelled navigation.
        }
        catch (Exception exception) when (exception is JSDisconnectedException or JSException)
        {
            _error = "The editor could not navigate to the requested position. Your draft is unchanged.";
            StateHasChanged();
        }
    }

    private static IEnumerable<(string Text, bool IsMatch)> SearchExcerpt(MemorySearchHit hit)
    {
        // Submatch offsets refer to the original UTF-8 record. A clipped excerpt has no original start offset.
        if (hit.ExcerptTruncated)
        {
            yield return (hit.Excerpt, false);
            yield break;
        }

        var bytes = Encoding.UTF8.GetBytes(hit.Excerpt);
        var previous = 0;
        foreach (var span in hit.Submatches)
        {
            if (span.StartByte < previous || span.EndByte > bytes.Length || span.StartByte >= span.EndByte)
                continue;

            if (span.StartByte > previous)
            {
                yield return (Encoding.UTF8.GetString(bytes, previous, span.StartByte - previous), false);
            }

            yield return (Encoding.UTF8.GetString(bytes, span.StartByte, span.EndByte - span.StartByte), true);
            previous = span.EndByte;
        }

        if (previous < bytes.Length)
        {
            yield return (Encoding.UTF8.GetString(bytes, previous, bytes.Length - previous), false);
        }
    }

    private Task AddBindingAsync() => RunBusyAsync(async () =>
    {
        if (Accept(await Admin.ChangeBindingAsync(_selected!.MemoryProjectId, _newBinding ?? string.Empty, false, _lifetime.Token)))
        {
            _newBinding = null;
            await LoadBindingsAsync();
            if (_error is null)
            {
                _message = "Binding added or already active.";
            }
        }
    });

    private Task RemoveBindingAsync(string context) => RunBusyAsync(async () =>
    {
        if (!await _module!.InvokeAsync<bool>("confirmRemoval", _lifetime.Token, context))
            return;
        if (Accept(await Admin.ChangeBindingAsync(_selected!.MemoryProjectId, context, true, _lifetime.Token)))
        {
            await LoadBindingsAsync();
            if (_error is null)
            {
                _message = "Binding removed.";
            }
        }
    });

    private Task CopyBindingAsync(string context) => RunBusyAsync(async () =>
    {
        var copied = await _module!.InvokeAsync<bool>("copyText", _lifetime.Token, context);
        _message = copied ? "Context ID copied." : "Automatic clipboard access is unavailable. Copy the context ID manually.";
    });

    private Task ReloadNoteAsync()
    {
        return OpenNoteAsync(_loadedPath!);
    }

    private Task OpenNoteAsync(string path)
    {
        if (!CanManageNotes())
            return Task.CompletedTask;

        return RunBusyAsync(async () =>
        {
            if (!await ConfirmDiscardAsync())
                return;
            try
            {
                await LoadNoteAsync(path);
            }
            finally
            {
                await EndNavigationAsync();
            }
        });
    }

    private async Task<bool> LoadNoteAsync(string path)
    {
        var result = await Admin.ReadAsync(_selected!.MemoryProjectId, path, _lifetime.Token);
        if (!Accept(result))
            return false;
        var note = result.Data!;
        if (!note.IsComplete || note.ByteOffset != 0 || note.TotalBytes != note.ReturnedBytes)
            throw new MemoryFileException(ErrorCode.InvalidContent);
        // A complete stream avoids a large render diff and keeps the text out of component binding events.
        using var bytes = new MemoryStream(WebNoteContent.CreateTransfer(WebNoteContent.ForEditor(note.Content)), writable: false);
        using var reference = new DotNetStreamReference(bytes, leaveOpen: true);
        // Invalidate the previous identity before a transfer whose acknowledgement may be lost.
        _loadId = null;
        _editorStateUncertain = true;
        var loadId = Guid.NewGuid().ToString("N");
        await _module!.InvokeVoidAsync("load", _lifetime.Token, _editor, reference, bytes.Length, loadId);
        _loadExternalImages = false;
        _loadedPath = note.Path;
        _loadedHash = note.ContentHash;
        _loadId = loadId;
        _editorStateUncertain = false;
        _pendingSearchLine = null;
        _pendingFind = false;
        return true;
    }

    private Task SetDarkModeAsync(bool darkMode) => RunBusyAsync(async () =>
    {
        await _module!.InvokeVoidAsync("setTheme", _lifetime.Token, darkMode);
        _isDarkMode = darkMode;
    });

    private Task SetEditorModeAsync(EditorMode mode) => RunBusyAsync(async () =>
    {
        if (mode != EditorMode.Editor && (_loadedPath is null || _loadedHash is null))
            return;
        await _module!.InvokeVoidAsync("setPreviewMode", _lifetime.Token, _editor, mode.ToString().ToLowerInvariant(), _loadExternalImages);
        _editorMode = mode;
    });

    private Task SetExternalImagesAsync(bool enabled) => RunBusyAsync(async () =>
    {
        await _module!.InvokeVoidAsync("setPreviewMode", _lifetime.Token, _editor, _editorMode.ToString().ToLowerInvariant(), enabled);
        _loadExternalImages = enabled;
    });

    private void ResetPreview()
    {
        _editorMode = EditorMode.Editor;
        _loadExternalImages = false;
    }

    private Task SaveAsync()
    {
        if (!CanMutateLoadedNote())
            return Task.CompletedTask;

        var loadId = _loadId!;
        var saveId = Guid.NewGuid().ToString("N");
        var projectId = _selected!.MemoryProjectId;
        var path = _loadedPath!;
        var hash = _loadedHash!;
        return RunBusyAsync(async () =>
        {
            var success = false;
            await Admin.RequireSessionAsync(_lifetime.Token);
            try
            {
                // The browser validates its loaded model identity before returning any bytes.
                await using var reference = await _module!.InvokeAsync<IJSStreamReference>("capture", _lifetime.Token, _editor, loadId, saveId);
                await using var stream = await reference.OpenReadStreamAsync(MemoryFileStore.MaximumBytes + 1L, _lifetime.Token);
                var edited = await WebNoteContent.ReadTransferAsync(stream, reference.Length, _lifetime.Token);
                // The transfer is finished before admission; SaveAsync revalidates the session and CAS.
                var result = await Admin.SaveAsync(projectId, path, hash, edited, _lifetime.Token);
                if (!Accept(result))
                {
                    if (result.Error?.Code == ErrorCode.Conflict)
                    {
                        _error = "Conflict: the note changed since it was loaded. Your draft is retained. Copy it before reloading and reconcile against the current note.";
                    }

                    return;
                }

                _loadedHash = result.Data!.ContentHash;
                success = true;
                _message = "Save completed.";
            }
            finally
            {
                if (!_lifetime.IsCancellationRequested)
                {
                    await _module!.InvokeVoidAsync("finishSave", _lifetime.Token, _editor, loadId, saveId, success);
                }
            }
        });
    }

    private async Task<bool> ConfirmDiscardAsync()
    {
        return await _module!.InvokeAsync<bool>("beginNavigation", _lifetime.Token, _editor);
    }

    private async Task EndNavigationAsync()
    {
        if (!_lifetime.IsCancellationRequested)
        {
            var editable = _selected is { Status: ProjectStatus.Active, DeletionPending: false } && _loadId is not null;
            await _module!.InvokeVoidAsync("endNavigation", _lifetime.Token, _editor, editable);
        }
    }

    private bool Accept<T>(AdministrationResponse<T> result) where T : class
    {
        if (result.Ok)
            return true;
        _error = result.Error!.Message;
        return false;
    }

    private async Task RunBusyAsync(Func<Task> action)
    {
        if (_busy || _lifetime.IsCancellationRequested)
            return;
        _busy = true;
        _error = null;
        _message = null;
        try
        {
            await action();
        }
        catch (Exception exception) when (exception is SecurityException or UnauthorizedAccessException)
        {
            _error = "Your session has ended. Copy any unsaved draft before signing in again.";
        }
        catch (MemoryFileException exception)
        {
            _error = AdministrationError.Create(exception.Code, exception.Details).Message;
        }
        catch (OperationCanceledException) when (_lifetime.IsCancellationRequested)
        {
            // Component disposal cancelled this operation.
        }
        catch (Exception exception) when (exception is JSDisconnectedException or JSException or IOException or TimeoutException or OperationCanceledException)
        {
            _error = "The browser transfer did not complete or the connection was lost. Copy any retained draft and reload the note if its editor state is uncertain. Check the server state before retrying an uncertain operation.";
        }
        finally
        {
            _busy = false;
        }
    }

    private static string ProjectLabel(ProjectAdministrationState project)
    {
        return project.DeletionPending ? "Deletion pending" : project.Status.ToString();
    }

    #endregion
}
