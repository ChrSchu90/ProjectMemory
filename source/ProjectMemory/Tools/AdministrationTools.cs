namespace ProjectMemory.Tools;

using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using ProjectMemory.MemoryFiles;
using ProjectMemory.Project;
using ProjectMemory.Routing;
using ProjectMemory.Search;

/// <summary>
/// Exposes project and context administration operations as attributed MCP methods.
/// </summary>
/// <param name="projectManager">The project manager owning validated registry operations.</param>
/// <param name="deletion">Coordinates durable project deletion.</param>
/// <param name="logger">The logger used to record storage failure types without infrastructure details.</param>
[McpServerToolType]
internal sealed class AdministrationTools(ProjectManager projectManager, ProjectDeletion deletion, ILogger<AdministrationTools> logger)
{
    #region Static Fields

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerOptions.Default)
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        Converters =
        {
            new JsonStringEnumConverter<ErrorCode>(allowIntegerValues: false),
            new JsonStringEnumConverter<ErrorReason>(allowIntegerValues: false),
            new JsonStringEnumConverter<ErrorUnit>(allowIntegerValues: false),
            new JsonStringEnumConverter<SearchSyntax>(allowIntegerValues: false),
            new JsonStringEnumConverter<SearchEngine>(allowIntegerValues: false),
            new JsonStringEnumConverter<SearchCase>(allowIntegerValues: false),
            new JsonStringEnumConverter<SearchBoundary>(allowIntegerValues: false),
            new JsonStringEnumConverter<SearchView>(allowIntegerValues: false),
            new JsonStringEnumConverter<ProjectStatus>(allowIntegerValues: false)
        }
    };

    #endregion

    #region Private Fields

    #endregion

    #region Constructors

    #endregion

    #region Properties

    /// <summary>
    /// Gets a host-owned copy of the serializer settings used for schemas and responses.
    /// </summary>
    internal static JsonSerializerOptions SerializerOptions => new(JsonOptions);

    #endregion

    #region Public Methods

    /// <summary>
    /// Resolves an exact active binding and its project, including archived projects.
    /// </summary>
    /// <param name="context_id">The exact context ID selecting the project.</param>
    /// <param name="cancellationToken">The token used to cancel the operation.</param>
    /// <returns>A task containing the structured result or a structured error.</returns>
    [McpServerTool(Name = "resolve_context", ReadOnly = true, Destructive = false, Idempotent = true, OpenWorld = false, UseStructuredContent = true, OutputSchemaType = typeof(AdministrationResponse<ProjectContextResult>))]
    [Description("Resolve a known exact context ID to its active or archived project and all bindings of that project. Does not create or bind a context. Git origin derivation and the no-remotes requirement for local: are client responsibilities.")]
    public Task<CallToolResult> ResolveContextAsync(
        [Description("Exact case-sensitive git:, chat: or local: context ID."), RegularExpression("^(git|chat|local):[!-~]{1,255}$")] string context_id,
        CancellationToken cancellationToken = default)
    {
        return ExecuteAsync(() => projectManager.ResolveAsync(context_id, cancellationToken));
    }

    /// <summary>
    /// Creates an active project and its initial active binding atomically.
    /// </summary>
    /// <param name="context_id">The exact initial context ID.</param>
    /// <param name="project_name">The requested project display name.</param>
    /// <param name="cancellationToken">The token used to cancel the operation.</param>
    /// <returns>A task containing the structured result or a structured error.</returns>
    [McpServerTool(Name = "create_project", ReadOnly = false, Destructive = false, Idempotent = false, OpenWorld = false, UseStructuredContent = true, OutputSchemaType = typeof(AdministrationResponse<ProjectContextResult>))]
    [Description("Create an active project with a server-issued immutable ID and the supplied initial active binding in one transaction. Both the name and context must be available. Obtain explicit user approval.")]
    public Task<CallToolResult> CreateProjectAsync(
        [Description("Exact case-sensitive git:, chat: or local: context ID."), RegularExpression("^(git|chat|local):[!-~]{1,255}$")] string context_id,
        [Description("Project display name, from 1 through 255 characters."), MinLength(1), MaxLength(255)] string project_name,
        CancellationToken cancellationToken = default)
    {
        return ExecuteAsync(() => projectManager.CreateProjectAsync(context_id, project_name, cancellationToken));
    }

    /// <summary>
    /// Renames the resolved project without changing its identity or bindings.
    /// </summary>
    /// <param name="context_id">The exact context ID selecting the project.</param>
    /// <param name="expected_project_id">The previously observed immutable project UUID.</param>
    /// <param name="project_name">The requested project display name.</param>
    /// <param name="cancellationToken">The token used to cancel the operation.</param>
    /// <returns>A task containing the structured result or a structured error.</returns>
    [McpServerTool(Name = "rename_project", ReadOnly = false, Destructive = false, Idempotent = true, OpenWorld = false, UseStructuredContent = true, OutputSchemaType = typeof(AdministrationResponse<ProjectChangeResult>))]
    [Description("Rename the active or archived project selected by context_id, preserving its immutable UUID, status, files and bindings. Names are case-sensitive; an existing name returns ALREADY_EXISTS. Obtain explicit user approval. Stop on PROJECT_MISMATCH.")]
    public Task<CallToolResult> RenameProjectAsync(
        [Description("Exact case-sensitive git:, chat: or local: context ID."), RegularExpression("^(git|chat|local):[!-~]{1,255}$")] string context_id,
        [Description("Previously verified immutable project UUID for this context, in hyphenated form.")] string expected_project_id,
        [Description("Project display name, from 1 through 255 characters."), MinLength(1), MaxLength(255)] string project_name,
        CancellationToken cancellationToken = default)
    {
        return ExecuteAsync(() => projectManager.RenameProjectAsync(context_id, expected_project_id, project_name, cancellationToken));
    }

    /// <summary>
    /// Archives the resolved project while preserving its identity and bindings.
    /// </summary>
    /// <param name="context_id">The exact context ID selecting the project.</param>
    /// <param name="expected_project_id">The previously observed immutable project UUID.</param>
    /// <param name="cancellationToken">The token used to cancel the operation.</param>
    /// <returns>A task containing the structured result or a structured error.</returns>
    [McpServerTool(Name = "archive_project", ReadOnly = false, Destructive = false, Idempotent = true, OpenWorld = false, UseStructuredContent = true, OutputSchemaType = typeof(AdministrationResponse<ProjectChangeResult>))]
    [Description("Archive the project selected by context_id, preserving files and bindings while blocking scoped memory operations. Obtain explicit user approval. Stop on PROJECT_MISMATCH.")]
    public Task<CallToolResult> ArchiveProjectAsync(
        [Description("Exact case-sensitive git:, chat: or local: context ID."), RegularExpression("^(git|chat|local):[!-~]{1,255}$")] string context_id,
        [Description("Previously verified immutable project UUID for this context, in hyphenated form.")] string expected_project_id,
        CancellationToken cancellationToken = default)
    {
        return ExecuteAsync(() => projectManager.SetProjectStatusAsync(context_id, expected_project_id, ProjectStatus.Archived, cancellationToken));
    }

    /// <summary>
    /// Reactivates the resolved project without changing its bindings.
    /// </summary>
    /// <param name="context_id">The exact context ID selecting the project.</param>
    /// <param name="expected_project_id">The previously observed immutable project UUID.</param>
    /// <param name="cancellationToken">The token used to cancel the operation.</param>
    /// <returns>A task containing the structured result or a structured error.</returns>
    [McpServerTool(Name = "reactivate_project", ReadOnly = false, Destructive = false, Idempotent = true, OpenWorld = false, UseStructuredContent = true, OutputSchemaType = typeof(AdministrationResponse<ProjectChangeResult>))]
    [Description("Reactivate the project selected by context_id, retaining its files and bindings. Obtain explicit user approval. Stop on PROJECT_MISMATCH.")]
    public Task<CallToolResult> ReactivateProjectAsync(
        [Description("Exact case-sensitive git:, chat: or local: context ID."), RegularExpression("^(git|chat|local):[!-~]{1,255}$")] string context_id,
        [Description("Previously verified immutable project UUID for this context, in hyphenated form.")] string expected_project_id,
        CancellationToken cancellationToken = default)
    {
        return ExecuteAsync(() => projectManager.SetProjectStatusAsync(context_id, expected_project_id, ProjectStatus.Active, cancellationToken));
    }

    /// <summary>
    /// Adds or confirms a binding for the resolved active or archived project.
    /// </summary>
    /// <param name="context_id">The exact context ID selecting the project.</param>
    /// <param name="expected_project_id">The previously observed immutable project UUID.</param>
    /// <param name="new_context_id">The exact additional context ID to bind.</param>
    /// <param name="cancellationToken">The token used to cancel the operation.</param>
    /// <returns>A task containing the structured result or a structured error.</returns>
    [McpServerTool(Name = "bind_context", ReadOnly = false, Destructive = false, Idempotent = true, OpenWorld = false, UseStructuredContent = true, OutputSchemaType = typeof(AdministrationResponse<ProjectChangeResult>))]
    [Description("With explicit user approval, bind new_context_id to the project selected by the existing context_id. Confirm an identical active binding; refuse a different owner. Stop on PROJECT_MISMATCH. Return the affected context and all current project bindings.")]
    public Task<CallToolResult> BindContextAsync(
        [Description("Exact case-sensitive git:, chat: or local: context ID."), RegularExpression("^(git|chat|local):[!-~]{1,255}$")] string context_id,
        [Description("Previously verified immutable project UUID for this context, in hyphenated form.")] string expected_project_id,
        [Description("Exact additional git:, chat: or local: context ID."), RegularExpression("^(git|chat|local):[!-~]{1,255}$")] string new_context_id,
        CancellationToken cancellationToken = default)
    {
        return ExecuteAsync(() => projectManager.BindAsync(context_id, expected_project_id, new_context_id, cancellationToken));
    }

    /// <summary>
    /// Removes the exact active binding while retaining at least one active binding.
    /// </summary>
    /// <param name="context_id">The exact active context binding to remove.</param>
    /// <param name="expected_project_id">The previously observed immutable project UUID.</param>
    /// <param name="cancellationToken">The token used to cancel the operation.</param>
    /// <returns>A task containing the structured result or a structured error.</returns>
    [McpServerTool(Name = "unbind_context", ReadOnly = false, Destructive = true, Idempotent = true, OpenWorld = false, UseStructuredContent = true, OutputSchemaType = typeof(AdministrationResponse<ProjectChangeResult>))]
    [Description("With explicit user approval, remove the named active context binding. Preserve its project, files and other bindings. Refuse LAST_BINDING; bind another context first or delete the project. Stop on PROJECT_MISMATCH. Return the removed context and all remaining project bindings.")]
    public Task<CallToolResult> UnbindContextAsync(
        [Description("Exact case-sensitive git:, chat: or local: context ID."), RegularExpression("^(git|chat|local):[!-~]{1,255}$")] string context_id,
        [Description("Previously verified immutable project UUID for this context, in hyphenated form.")] string expected_project_id,
        CancellationToken cancellationToken = default)
    {
        return ExecuteAsync(() => projectManager.UnbindAsync(context_id, expected_project_id, cancellationToken));
    }

    /// <summary>
    /// Permanently deletes the resolved project, including all files and bindings.
    /// </summary>
    /// <param name="context_id">The exact context ID selecting the project.</param>
    /// <param name="expected_project_id">The previously observed immutable project UUID.</param>
    /// <param name="cancellationToken">The token used to cancel the operation.</param>
    /// <returns>A task containing the structured result or a structured error.</returns>
    [McpServerTool(Name = "delete_project", ReadOnly = false, Destructive = true, Idempotent = true, OpenWorld = false, UseStructuredContent = true, OutputSchemaType = typeof(AdministrationResponse<ProjectDeletionResult>))]
    [Description("Permanently delete the active or archived project selected by context_id, including all files and context bindings, in one call. Resume a pending deletion only for the same context and expected UUID. Obtain explicit approval for the exact project; no server-side second confirmation. Stop on PROJECT_MISMATCH.")]
    public Task<CallToolResult> DeleteProjectAsync(
        [Description("Exact case-sensitive git:, chat: or local: context ID."), RegularExpression("^(git|chat|local):[!-~]{1,255}$")] string context_id,
        [Description("Previously verified immutable project UUID for this context, in hyphenated form.")] string expected_project_id,
        CancellationToken cancellationToken = default)
    {
        return ExecuteAsync(() => deletion.DeleteAsync(context_id, expected_project_id, cancellationToken));
    }

    /// <summary>
    /// Applies the administration contract's closed arguments and fixed version to generated schemas before serving requests.
    /// </summary>
    /// <param name="tools">The attributed tools registered in the current application's service provider.</param>
    internal static void ConfigureSchemas(IEnumerable<McpServerTool> tools)
    {
        foreach (var tool in tools)
        {
            // SDK method schemas omit additionalProperties; close them once at startup, before concurrent requests.
            var input = JsonNode.Parse(tool.ProtocolTool.InputSchema.GetRawText())!.AsObject();
            input["additionalProperties"] = false;
            if (input["properties"]?["expected_project_id"] is JsonObject expectedProjectId)
            {
                expectedProjectId["type"] = "string";
                expectedProjectId["format"] = "uuid";
            }

            if (tool.ProtocolTool.Name == "search_memories")
            {
                SearchRequest.DescribeSchema(input);
            }

            tool.ProtocolTool.InputSchema = JsonSerializer.SerializeToElement(input);
            var output = JsonNode.Parse(tool.ProtocolTool.OutputSchema!.Value.GetRawText())!.AsObject();
            output["properties"]!["contract_version"]!["const"] = AdministrationResponse<object>.CurrentContractVersion;
            tool.ProtocolTool.OutputSchema = JsonSerializer.SerializeToElement(output);
        }
    }

    /// <summary>
    /// Checks flat tool arguments before SDK binding so malformed calls retain the administration error contract.
    /// </summary>
    /// <param name="next">The SDK handler that binds arguments and invokes the attributed method.</param>
    /// <returns>A handler that rejects missing, unknown and incorrectly typed arguments with a structured error.</returns>
    internal static McpRequestHandler<CallToolRequestParams, CallToolResult> ValidateArguments(McpRequestHandler<CallToolRequestParams, CallToolResult> next)
    {
        return async (request, cancellationToken) =>
        {
            if (request.MatchedPrimitive is not McpServerTool tool)
                return await next(request, cancellationToken).ConfigureAwait(false);

            var schema = tool.ProtocolTool.InputSchema;
            var properties = schema.GetProperty("properties");
            var arguments = request.Params.Arguments;
            if (arguments is not null)
            {
                foreach (var argument in arguments)
                {
                    if (!properties.TryGetProperty(argument.Key, out var property))
                        return Encode(AdministrationResponse<object>.Failure(ErrorCode.InvalidArgument));

                    if (!IsValidArgument(property, argument.Value))
                        return Encode(AdministrationResponse<object>.Failure(argument.Key is "context_id" or "new_context_id" ? ErrorCode.InvalidContext : ErrorCode.InvalidArgument));
                }
            }

            if (schema.TryGetProperty("required", out var required))
            {
                foreach (var field in required.EnumerateArray())
                {
                    var name = field.GetString()!;
                    if (arguments is null || !arguments.ContainsKey(name))
                        return Encode(AdministrationResponse<object>.Failure(name is "context_id" or "new_context_id" ? ErrorCode.InvalidContext : ErrorCode.InvalidArgument));
                }
            }

            return await next(request, cancellationToken).ConfigureAwait(false);
        };
    }

    /// <summary>
    /// Encodes results and maps expected storage failures to safe MCP errors.
    /// </summary>
    /// <param name="operation">The typed tool operation.</param>
    /// <param name="logger">The logger for safe storage diagnostics.</param>
    /// <returns>A structured response and equivalent JSON text fallback.</returns>
    internal static async Task<CallToolResult> ExecuteAsync<TData>(Func<Task<AdministrationResponse<TData>>> operation, ILogger logger) where TData : class
    {
        try
        {
            return Encode(await operation().ConfigureAwait(false));
        }
        catch (MemoryFileException exception)
        {
            return Encode(AdministrationResponse<TData>.Failure(exception.Code, exception.Details));
        }
        catch (Exception exception) when (exception is SqliteException or DbUpdateException or IOException or UnauthorizedAccessException)
        {
            logger.LogError("Storage operation failed ({ErrorType}).", exception.GetType().Name);
            return Encode(AdministrationResponse<TData>.Failure(ErrorCode.StorageUnavailable));
        }
    }

    #endregion

    #region Private Methods

    private Task<CallToolResult> ExecuteAsync<TData>(Func<Task<AdministrationResponse<TData>>> operation) where TData : class =>
        ExecuteAsync(operation, logger);

    private static bool IsValidArgument(JsonElement property, JsonElement value)
    {
        // String enum schemas may omit type. Check exact wire names before SDK binding,
        // whose standard enum converter also accepts case-insensitive names.
        if (property.TryGetProperty("enum", out var allowedValues))
            return IsValidString(value, allowedValues);

        var type = property.GetProperty("type");
        bool HasType(string name) => type.ValueKind == JsonValueKind.String ? type.GetString() == name
            : type.EnumerateArray().Any(item => item.GetString() == name);
        if (value.ValueKind == JsonValueKind.Null)
            return HasType("null");
        if (HasType("integer"))
            return value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out _);
        if (HasType("boolean"))
            return value.ValueKind is JsonValueKind.True or JsonValueKind.False;
        if (HasType("object"))
            return value.ValueKind == JsonValueKind.Object && value.EnumerateObject().All(member =>
                property.GetProperty("properties").TryGetProperty(member.Name, out var child) && IsValidArgument(child, member.Value));
        if (HasType("array"))
            return value.ValueKind == JsonValueKind.Array
                && (!property.TryGetProperty("maxItems", out var maxItems) || value.GetArrayLength() <= maxItems.GetInt32())
                && value.EnumerateArray().All(item => IsValidArgument(property.GetProperty("items"), item));
        return IsValidString(value);
    }

    private static bool IsValidString(JsonElement value, JsonElement allowedValues = default)
    {
        if (value.ValueKind != JsonValueKind.String)
            return false;
        try
        {
            // Reject malformed escaped UTF-16 before SDK parameter binding can expose a parser exception.
            return value.GetString() is { } text && (allowedValues.ValueKind == JsonValueKind.Undefined
                || allowedValues.EnumerateArray().Any(item => item.ValueKind == JsonValueKind.String && item.GetString() == text));
        }
        catch (InvalidOperationException)
        {
            return false;
        }
    }

    private static CallToolResult Encode<TData>(AdministrationResponse<TData> response) where TData : class
    {
        var content = JsonSerializer.SerializeToElement(response, JsonOptions);
        return new CallToolResult { IsError = !response.Ok, StructuredContent = content, Content = [new TextContentBlock { Text = content.GetRawText() }] };
    }

    #endregion
}

/// <summary>
/// Describes a binding of the selected project.
/// </summary>
/// <param name="ContextId">The exact case-sensitive context key.</param>
/// <param name="Active">Whether the binding itself is active, independently of project archival.</param>
internal sealed record ProjectBindingDetails(string ContextId, bool Active);

/// <summary>
/// Describes a project resolved or created through one exact context.
/// </summary>
/// <param name="ContextId">The context used for resolution or initial creation.</param>
/// <param name="ProjectId">The immutable project UUID.</param>
/// <param name="ProjectName">The display name of the selected project.</param>
/// <param name="Status">The current project lifecycle status.</param>
/// <param name="Bindings">All bindings of this project, ordered by exact context ID.</param>
internal sealed record ProjectContextResult(string ContextId, Guid ProjectId, string ProjectName, ProjectStatus Status, IReadOnlyList<ProjectBindingDetails> Bindings);

/// <summary>
/// Describes the resulting project state after an administrative change.
/// </summary>
/// <param name="ContextId">The selected context, or the binding added or removed by a binding mutation.</param>
/// <param name="ProjectId">The immutable project UUID.</param>
/// <param name="ProjectName">The resulting display name.</param>
/// <param name="Status">The resulting lifecycle status.</param>
/// <param name="Bindings">All remaining bindings of this project, ordered by exact context ID.</param>
/// <param name="Changed">Whether the requested operation changed persisted state.</param>
internal sealed record ProjectChangeResult(string ContextId, Guid ProjectId, string ProjectName, ProjectStatus Status, IReadOnlyList<ProjectBindingDetails> Bindings, bool Changed);

/// <summary>
/// Confirms complete removal of the selected project, its files and its bindings.
/// </summary>
/// <param name="ProjectId">The deleted immutable project UUID.</param>
/// <param name="ProjectName">The display name before deletion.</param>
/// <param name="Deleted">True only after complete deletion.</param>
internal sealed record ProjectDeletionResult(Guid ProjectId, string ProjectName, bool Deleted);
