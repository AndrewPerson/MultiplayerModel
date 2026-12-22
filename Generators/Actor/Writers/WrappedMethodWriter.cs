using SourceGenUtils;

namespace MultiplayerModel.Generators.Actor.Writers;

public static class WrappedMethodWriter
{
    public static void Write(IndentedTextWriter writer, MessageHandlerMethod method)
    {
        var methodMessageType = Types.MethodMessage(method);

        if (method.ContainingType.Namespace != null)
        {
            writer.WriteLine($"namespace {method.ContainingType.Namespace};");
            writer.WriteLine();
        }

        writer.WriteLine($"public static class {method.ContainingType.Type}{method.MethodName}WrappedExtension");
        using (writer.WriteBlock("{", "}"))
        {
            if (method.ExtensionType == null)
            {
                var parameterList = method.Parameters
                    .Where(p => p.Component == MessageHandlerParameter.MessageComponent.None)
                    .Prepend(new(Types.IContainerType, "actorContainer",
                        MessageHandlerParameter.MessageComponent.None))
                    .Select(p => $"{p.Type} {p.Name}")
                    .Prepend($"this {Types.ActorWithId(method.ContainingType)} self")
                    .ToList();

                writer.WriteLine($"public static {Types.ActorWithId(method.ContainingType)} {method.MethodName}({string.Join(", ", parameterList)})");
                using (writer.WriteBlock("{", "}"))
                {
                    var messageParameterList = method.Parameters
                        .Where(p => p.Component == MessageHandlerParameter.MessageComponent.None)
                        .Select(p => $"{p.Name}: {p.Name}")
                        .ToList();

                    writer.WriteLine($"var result = actorContainer.SendMessage(self.Id, new {methodMessageType}({string.Join(", ", messageParameterList)}));");
                    writer.WriteLine($"return result is null ? self : new {Types.ActorWithId(method.ContainingType)}(self.Id, result);");
                }
            }
            else
            {
                var parameters = method.Parameters.ToList();
                var actorParameter = parameters[0];
                actorParameter = actorParameter with { Type = Types.ActorWithId(actorParameter.Type) };
                parameters[0] = actorParameter;
                
                var parameterList = parameters
                    .Where(p => p.Component == MessageHandlerParameter.MessageComponent.None)
                    .Select(p => $"{p.Type} {p.Name}")
                    .ToList();

                parameterList.Insert(1, $"{Types.IContainerType} actorContainer");

                writer.WriteLine($"public static {method.ContainingType} {method.MethodName}(this {string.Join(", ", parameterList)})");
                using (writer.WriteBlock("{", "}"))
                {
                    var messageParameterList = parameters
                        .Skip(1)
                        .Where(p => p.Component == MessageHandlerParameter.MessageComponent.None)
                        .Select(p => $"{p.Name}: {p.Name}")
                        .ToList();

                    writer.WriteLine($"var result = actorContainer.SendMessage({actorParameter.Name}.Id, new {methodMessageType}({string.Join(", ", messageParameterList)}));");
                    writer.WriteLine($"return result is null ? {actorParameter.Name} : new {Types.ActorWithId(actorParameter.Type)}({actorParameter.Name}.Id, result);");
                }
            }
        }
    }
}