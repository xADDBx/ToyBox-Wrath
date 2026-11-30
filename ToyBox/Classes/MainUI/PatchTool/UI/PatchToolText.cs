using ModKit;
using System;
using System.Linq;
using System.Reflection;

namespace ToyBox.PatchTool;

internal static class PatchToolText {
    internal static string TypeCaption(Type type) => $"ToyBox.PatchTool.Type.{type.FullName}".localize(type.Name);

    internal static string FieldCaption(FieldInfo field) =>
        $"ToyBox.PatchTool.Field.{field.DeclaringType.FullName}.{field.Name}".localize(field.Name);

    internal static string EnumCaption(Type type, string name) =>
        $"ToyBox.PatchTool.Enum.{type.FullName}.{name}".localize(name);

    internal static string EnumValueCaption(Enum value) => string.Join(", ",
        value.ToString().Split(new[] { ", " }, StringSplitOptions.None).Select(name => EnumCaption(value.GetType(), name)));

    internal static string OperationCaption(PatchOperation.PatchOperationType operation) =>
        $"ToyBox.PatchTool.Operation.{operation}".localize(operation.ToString());
}
