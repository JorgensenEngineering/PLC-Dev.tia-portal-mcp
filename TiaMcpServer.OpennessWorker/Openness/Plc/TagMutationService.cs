using Siemens.Engineering;
using Siemens.Engineering.SW;
using Siemens.Engineering.SW.Tags;
using TiaMcpServer.Contracts.Paths;
using TiaMcpServer.Contracts.Plc;
using TiaMcpServer.Contracts.Worker;
using TiaMcpServer.OpennessWorker.Openness.Infrastructure;
using TiaMcpServer.OpennessWorker.Worker;

namespace TiaMcpServer.OpennessWorker.Openness.Plc;

public static class TagMutationService
{
    public static TagMutationResultInfo CreateTagTable(
        ProjectBase project,
        string? plcName,
        string tableName,
        string? folderPath,
        string? unitName = null
    )
    {
        RequireName(tableName, "TableName");
        var location = ResolveGroup(project, plcName, folderPath, unitName);

        PlcWriteExecutionScope.MarkPossible();
        var table = location.Group.TagTables.Create(tableName);
        var actualName = table.Name;
        Capture(location, "TagTable", actualName, null);
        return Result("create_tag_table", project, location, actualName, null, null);
    }

    public static TagMutationResultInfo DeleteTagTable(
        ProjectBase project,
        string? plcName,
        string tableName,
        string? folderPath,
        string? unitName = null
    )
    {
        var location = ResolveTable(project, plcName, tableName, folderPath, unitName);
        Capture(location, "TagTable", null);
        PlcWriteExecutionScope.MarkPossible();
        location.Table.Delete();
        return Result("delete_tag_table", project, location, null, null);
    }

    public static TagMutationResultInfo CreateTag(
        ProjectBase project,
        string? plcName,
        string tableName,
        string? folderPath,
        string name,
        string dataType,
        string? logicalAddress,
        string? unitName = null
    )
    {
        RequireName(name, "Name");
        RequireName(dataType, "DataType");
        var location = ResolveTable(project, plcName, tableName, folderPath, unitName);

        PlcWriteExecutionScope.MarkPossible();
        var tag = location.Table.Tags.Create(name, dataType, logicalAddress ?? string.Empty);
        var actualName = tag.Name;
        Capture(location, "Tag", actualName);
        return Result("create_tag", project, location, actualName, null);
    }

    public static TagMutationResultInfo UpdateTag(
        ProjectBase project,
        string? plcName,
        string tableName,
        string? folderPath,
        string name,
        string? newName,
        string? dataType,
        string? logicalAddress,
        bool? externalAccessible,
        bool? externalVisible,
        bool? externalWritable,
        string? unitName = null
    )
    {
        RequireName(name, "Name");
        var resolved = TagTargetResolver.Resolve(
            project,
            plcName,
            tableName,
            folderPath,
            name,
            unitName
        );
        var tag = resolved.Tag;
        var actualTableName = resolved.Table.Name;
        var actualName = tag.Name;
        var owner = new OwnerIdentity(
            resolved.DeviceName,
            resolved.PlcName,
            resolved.UnitName,
            resolved.FolderPath
        );
        Capture(owner, "Tag", actualTableName, actualName);
        var (before, beforeError) = TryReadTagState();

        // A colliding native rename can return without changing Name. Check it before other setters.
        if (!string.IsNullOrWhiteSpace(newName))
        {
            PlcWriteExecutionScope.MarkPossible();
            PlcWriteExecutionScope.ClearTarget();
            tag.Name = newName!;
            actualName = tag.Name;
            Capture(owner, "Tag", actualTableName, actualName);
            if (!string.Equals(actualName, newName, StringComparison.Ordinal))
            {
                throw new WorkerOperationException(
                    WorkerFailureCategories.PostconditionFailed,
                    $"update_tag: Portal did not rename tag '{name}' to '{newName}'; the tag is still named '{actualName}'. "
                        + "Another object may already hold that name. No other property was changed."
                );
            }
        }

        if (!string.IsNullOrWhiteSpace(dataType))
        {
            PlcWriteExecutionScope.MarkPossible();
            tag.DataTypeName = dataType!;
        }
        if (logicalAddress is not null)
        {
            PlcWriteExecutionScope.MarkPossible();
            tag.LogicalAddress = logicalAddress;
        }
        if (externalAccessible.HasValue)
        {
            PlcWriteExecutionScope.MarkPossible();
            tag.ExternalAccessible = externalAccessible.Value;
        }
        if (externalVisible.HasValue)
        {
            PlcWriteExecutionScope.MarkPossible();
            tag.ExternalVisible = externalVisible.Value;
        }
        if (externalWritable.HasValue)
        {
            PlcWriteExecutionScope.MarkPossible();
            tag.ExternalWritable = externalWritable.Value;
        }

        var (observed, observedError) = TryReadTagState();
        var result = Result("update_tag", project, owner, actualTableName, actualName, null);
        result.Before = before;
        result.Observed = observed;
        result.ReadBackError = beforeError ?? observedError;
        return result;

        (PlcTagStateInfo? State, string? Error) TryReadTagState()
        {
            try
            {
                return (ReadTagState(tag), null);
            }
            catch (Exception ex) when (PlcWriteExecutionScope.IsRecoverable(ex))
            {
                var error = $"{ex.GetType().Name}: {ex.Message}";
                return (
                    null,
                    error.Length <= EngineeringErrorInfo.MaxMessageChars
                        ? error
                        : error.Substring(0, EngineeringErrorInfo.MaxMessageChars)
                );
            }
        }
    }

    private static PlcTagStateInfo ReadTagState(PlcTag tag)
    {
        return new PlcTagStateInfo
        {
            Name = tag.Name,
            DataTypeName = tag.DataTypeName,
            LogicalAddress = tag.LogicalAddress ?? string.Empty,
            ExternalAccessible = ReadFlag(() => tag.ExternalAccessible),
            ExternalVisible = ReadFlag(() => tag.ExternalVisible),
            ExternalWritable = ReadFlag(() => tag.ExternalWritable),
        };

        static bool? ReadFlag(Func<bool> read)
        {
            try
            {
                return read();
            }
            catch (Exception ex)
                when (OpennessExceptions.IsRecoverablePropertyFailure(ex)
                    && PlcWriteExecutionScope.IsRecoverable(ex)
                )
            {
                return null;
            }
        }
    }

    public static TagMutationResultInfo DeleteTag(
        ProjectBase project,
        string? plcName,
        string tableName,
        string? folderPath,
        string name,
        string? unitName = null
    )
    {
        RequireName(name, "Name");
        var location = ResolveTable(project, plcName, tableName, folderPath, unitName);
        var tag =
            location.Table.Tags.Find(name)
            ?? throw NotFound($"Tag '{name}' was not found in tag table '{tableName}'.");
        var actualName = tag.Name;

        Capture(location, "Tag", actualName);
        PlcWriteExecutionScope.MarkPossible();
        tag.Delete();
        return Result("delete_tag", project, location, actualName, null);
    }

    public static TagMutationResultInfo CreateUserConstant(
        ProjectBase project,
        string? plcName,
        string tableName,
        string? folderPath,
        string name,
        string dataType,
        string value,
        string? unitName = null
    )
    {
        RequireName(name, "Name");
        RequireName(dataType, "DataType");
        var location = ResolveTable(project, plcName, tableName, folderPath, unitName);

        PlcWriteExecutionScope.MarkPossible();
        var constant = location.Table.UserConstants.Create(name);
        var actualName = constant.Name;
        Capture(location, "UserConstant", actualName);
        constant.DataTypeName = dataType;
        constant.Value = value;
        return Result("create_user_constant", project, location, null, actualName);
    }

    public static TagMutationResultInfo UpdateUserConstant(
        ProjectBase project,
        string? plcName,
        string tableName,
        string? folderPath,
        string name,
        string? dataType,
        string? value,
        string? unitName = null
    )
    {
        RequireName(name, "Name");
        var location = ResolveTable(project, plcName, tableName, folderPath, unitName);
        var constant =
            location.Table.UserConstants.Find(name)
            ?? throw NotFound($"User constant '{name}' was not found in tag table '{tableName}'.");
        var actualName = constant.Name;
        Capture(location, "UserConstant", actualName);

        if (!string.IsNullOrWhiteSpace(dataType))
        {
            PlcWriteExecutionScope.MarkPossible();
            constant.DataTypeName = dataType!;
        }
        if (value is not null)
        {
            PlcWriteExecutionScope.MarkPossible();
            constant.Value = value;
        }

        return Result("update_user_constant", project, location, null, actualName);
    }

    public static TagMutationResultInfo DeleteUserConstant(
        ProjectBase project,
        string? plcName,
        string tableName,
        string? folderPath,
        string name,
        string? unitName = null
    )
    {
        RequireName(name, "Name");
        var location = ResolveTable(project, plcName, tableName, folderPath, unitName);
        var constant =
            location.Table.UserConstants.Find(name)
            ?? throw NotFound($"User constant '{name}' was not found in tag table '{tableName}'.");
        var actualName = constant.Name;

        Capture(location, "UserConstant", actualName);
        PlcWriteExecutionScope.MarkPossible();
        constant.Delete();
        return Result("delete_user_constant", project, location, null, actualName);
    }

    private static TableLocation ResolveTable(
        ProjectBase project,
        string? plcName,
        string tableName,
        string? folderPath,
        string? unitName
    )
    {
        RequireName(tableName, "TableName");
        var owner = ResolveGroup(project, plcName, folderPath, unitName);
        var where = owner.Identity.UnitName is null
            ? $"'{NormalizeFolderPath(folderPath)}'"
            : $"'{NormalizeFolderPath(folderPath)}' of software unit '{owner.Identity.UnitName}'";
        var table =
            owner.Group.TagTables.Find(tableName)
            ?? throw NotFound($"Tag table '{tableName}' was not found in {where}.");
        return new TableLocation(owner, table, table.Name);
    }

    private static GroupLocation ResolveGroup(
        ProjectBase project,
        string? plcName,
        string? folderPath,
        string? unitName
    )
    {
        var found = PlcSoftwareLocator.FindUnique(project, plcName);
        var root = TagTargetResolver.ResolveOwner(found.Software, unitName);
        var resolved = TagTargetResolver.ResolveFolder(root.Root, folderPath);
        return new GroupLocation(
            new OwnerIdentity(
                found.DeviceName,
                found.Software.Name,
                root.UnitName,
                resolved.FolderPath
            ),
            resolved.Group
        );
    }

    internal static PlcTagTableGroup FindGroup(
        PlcTagTableGroup rootGroup,
        IReadOnlyList<string> folderPath
    )
    {
        PlcTagTableGroup group = rootGroup;
        foreach (var segment in folderPath)
        {
            group =
                group.Groups.Find(segment)
                ?? throw NotFound(
                    $"Tag table folder '/{string.Join("/", folderPath)}' was not found."
                );
        }
        return group;
    }

    private static void Capture(TableLocation location, string kind, string? name) =>
        Capture(location.Owner.Identity, kind, location.TableName, name);

    private static void Capture(GroupLocation owner, string kind, string tableName, string? name) =>
        Capture(owner.Identity, kind, tableName, name);

    private static void Capture(OwnerIdentity owner, string kind, string tableName, string? name)
    {
        if (!PlcWriteExecutionScope.IsEnabled)
            return;
        PlcWriteExecutionScope.SetTarget(
            new PlcWriteExecutionTargetInfo
            {
                Kind = kind,
                DeviceName = owner.DeviceName,
                PlcName = owner.PlcName,
                UnitName = owner.UnitName,
                FolderPath = owner.FolderPath,
                TableName = tableName,
                Name = name,
            }
        );
    }

    private static WorkerOperationException NotFound(string message) =>
        new(WorkerFailureCategories.TargetNotFound, message);

    private static string NormalizeFolderPath(string? folderPath) =>
        TagTargetResolver.NormalizeFolderPath(folderPath);

    private static void RequireName(string? value, string fieldName)
    {
        if (string.IsNullOrWhiteSpace(value))
            throw new InvalidOperationException($"{fieldName} is required.");
    }

    private static TagMutationResultInfo Result(
        string operation,
        ProjectBase project,
        GroupLocation location,
        string tableName,
        string? tagName,
        string? userConstantName
    ) => Result(operation, project, location.Identity, tableName, tagName, userConstantName);

    private static TagMutationResultInfo Result(
        string operation,
        ProjectBase project,
        TableLocation location,
        string? tagName,
        string? userConstantName
    ) =>
        Result(
            operation,
            project,
            location.Owner.Identity,
            location.TableName,
            tagName,
            userConstantName
        );

    private static TagMutationResultInfo Result(
        string operation,
        ProjectBase project,
        OwnerIdentity owner,
        string tableName,
        string? tagName,
        string? userConstantName
    ) =>
        new()
        {
            Operation = operation,
            ProjectPath = WindowsPath.FullNameOf(project.Path),
            PlcName = owner.PlcName,
            UnitName = owner.UnitName,
            TableName = tableName,
            FolderPath = owner.FolderPath,
            TagName = tagName,
            UserConstantName = userConstantName,
        };

    /// <summary>Actual owner of a tag-table folder: device, PLC, software unit (null at the PLC root) and folder.</summary>
    private sealed record OwnerIdentity(
        string DeviceName,
        string PlcName,
        string? UnitName,
        string FolderPath
    );

    private sealed record GroupLocation(OwnerIdentity Identity, PlcTagTableGroup Group);

    private sealed record TableLocation(GroupLocation Owner, PlcTagTable Table, string TableName);
}
