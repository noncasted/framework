using System;
using System.Collections.Generic;

namespace ContainerGenerator; 
internal static class ConstructorWriter {
    public static void WriteConstructor(
        CodeWriter writer,
        ScopePlan plan,
        ScopeGraph graph,
        string indent,
        string body) {
        writer.AppendLine(indent + "public " + plan.ClassName + "(");
        for (var i = 0; i < plan.CtorParams.Count; i++) {
            var param = plan.CtorParams[i];
            var comma = i + 1 < plan.CtorParams.Count ? "," : "";
            writer.AppendLine(body + param.Type + " " + param.Name + comma);
        }

        writer.AppendLine(indent + ") {");

        for (var i = 0; i < plan.CtorParams.Count; i++) {
            var param = plan.CtorParams[i];
            if (param.IsLifetime)
                writer.AppendLine(body + plan.LifetimeField + " = " + param.Name + ";");
            else if (param.IsParent)
                writer.AppendLine(body + plan.ParentField + " = " + param.Name + ";");
            else if (param.IsRequest)
                continue;
            else if (string.IsNullOrEmpty(param.FieldName) == false)
                writer.AppendLine(body + param.FieldName + " = " + param.Name + ";");
            else if (param.Slot >= 0 && param.Slot < plan.Slots.Count) {
                var slot = plan.Slots[param.Slot];
                if (slot.IsHole && string.IsNullOrEmpty(slot.FieldName) == false)
                    writer.AppendLine(body + slot.FieldName + " = " + param.Name + ";");
            }
        }

        for (var i = 0; i < plan.Slots.Count; i++) {
            var slot = plan.Slots[i];
            if (string.IsNullOrEmpty(slot.RegisteredField) == false)
                writer.AppendLine(body + slot.RegisteredField + " = request.IsRegistered(typeof(" + slot.ImplementationType + "));");
        }

        var ownedDisposables = new List<ScopePlan.Slot>();
        for (var i = 0; i < plan.DisposeOrder.Count; i++) {
            var slot = plan.Slots[plan.DisposeOrder[i]];
            if (slot.IsHole == false && string.IsNullOrEmpty(slot.FieldName) == false)
                ownedDisposables.Add(slot);
        }

        if (ownedDisposables.Count > 0) {
            writer.AppendLine(body + "try {");
            var inner = body + "    ";
            WriteAllSlotConstructions(writer, plan, graph, inner);
            writer.AppendLine(body + "}");
            writer.AppendLine(body + "catch {");
            for (var i = 0; i < ownedDisposables.Count; i++) {
                var slot = ownedDisposables[i];
                writer.AppendLine(inner + "try {");
                writer.AppendLine(inner + "    (" + slot.FieldName + " as global::System.IDisposable)?.Dispose();");
                writer.AppendLine(inner + "}");
                writer.AppendLine(inner + "catch {");
                writer.AppendLine(inner + "}");
            }

            writer.AppendLine(inner + "throw;");
            writer.AppendLine(body + "}");
        }
        else {
            WriteAllSlotConstructions(writer, plan, graph, body);
        }

        MarkerWriter.WriteMarkers(writer, plan, body);
        if (plan.HasContainerDiagnostics) {
            // Diagnostics exist only in the editor and a dev build; the benchmark turns them off with the flag.
            writer.AppendLine("#if UNITY_EDITOR || DEBUG");
            writer.AppendLine(body + "if (global::Internal.ContainerRegistryDebug.IsEnabled == true) {");
            writer.AppendLine(body + "    _diagnostics = new global::Internal.ContainerDiagnostics(");
            writer.AppendLine(body + "        " + EmitLiterals.Literal(plan.ClassName) + ",");
            writer.AppendLine(body + "        " + plan.ParentField + " != null ? " + plan.ParentField + ".Diagnostics : null,");
            writer.AppendLine(body + "        _registrationInfos,");
            writer.AppendLine(body + "        _buildOrder);");
            writer.AppendLine(body + "}");
            writer.AppendLine("#endif");
        }

        writer.AppendLine(indent + "}");
    }

    private static void WriteAllSlotConstructions(
        CodeWriter writer,
        ScopePlan plan,
        ScopeGraph graph,
        string indent) {
        var constructed = new HashSet<int>();
        for (var o = 0; o < graph.ConstructionOrder.Count; o++) {
            var index = graph.ConstructionOrder[o];
            if (index < 0 || index >= plan.Slots.Count)
                continue;
            WriteSlotConstruction(writer, plan, graph, index, indent, constructed);
        }

        for (var i = 0; i < plan.Slots.Count; i++) {
            if (constructed.Contains(i) == false)
                WriteSlotConstruction(writer, plan, graph, i, indent, constructed);
        }
    }

    private static void WriteSlotConstruction(
        CodeWriter writer,
        ScopePlan plan,
        ScopeGraph graph,
        int index,
        string indent,
        HashSet<int> constructed) {
        if (constructed.Add(index) == false)
            return;

        var slot = plan.Slots[index];
        if (slot.SkipEmit || slot.IsTransient)
            return;
        if (slot.IsSwitch) {
            WriteSwitchConstruction(writer, plan, graph, slot, indent);
            return;
        }
        if (slot.IsAlternative && slot.IsGroupPrimary == false)
            return;

        if (slot.IsHole && slot.IsInjectionsRepeat)
            return;

        if (slot.IsHole && string.IsNullOrEmpty(slot.InjectionsParamName) == false) {
            var injections = slot.InjectionsParamName;
            var target = slot.InjectionTargetName;
            writer.AppendLine(indent + "foreach (var " + target + " in " + injections + ") {");
            WriteConstructCall(writer, plan, graph, slot, target, indent + "    ");
            writer.AppendLine(indent + "}");
            return;
        }

        if (slot.IsHole) {
            WriteConstructCall(writer, plan, graph, slot, slot.FieldName, indent);
            return;
        }

        if (slot.IsAlternative && slot.IsGroupPrimary) {
            WriteAlternative(writer, plan, graph, slot, indent);
            return;
        }

        if (string.IsNullOrEmpty(slot.FieldName) || string.IsNullOrEmpty(slot.ImplementationType))
            return;

        writer.AppendLine(indent + slot.FieldName + " = " +
                          ArgumentExpressions.NewExpression(plan, graph, slot.ImplementationType, slot.Registration, "Constructor") + ";");
        WriteConstructCall(writer, plan, graph, slot, slot.FieldName, indent);
    }

    // A singleton of a switch arm: the field built by the value of the discriminant in the scope.
    private static void WriteSwitchConstruction(
        CodeWriter writer,
        ScopePlan plan,
        ScopeGraph graph,
        ScopePlan.Slot slot,
        string indent) {
        GraphEdge? discriminant = null;
        for (var i = 0; i < slot.Registration.Dependencies.Count; i++) {
            if (slot.Registration.Dependencies[i].Source == "Discriminant")
                discriminant = slot.Registration.Dependencies[i];
        }

        if (discriminant == null || string.IsNullOrEmpty(slot.FieldName))
            throw new InvalidOperationException("Generator switch '" + slot.CreateMethod + "' has no discriminant.");

        var assignment = slot.FieldName + " = " + slot.CreateMethod + "(" +
                         ArgumentExpressions.Argument(plan, graph, discriminant) +
                         (plan.NeedsRequest ? ", request" : "") + ");";
        if (slot.IsAlternative) {
            var checks = new List<string>();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            for (var a = 0; a < slot.Registration.Arms.Count; a++) {
                var impl = slot.Registration.Arms[a].ImplementationType;
                if (string.IsNullOrEmpty(impl) == false && seen.Add(impl))
                    checks.Add("request.IsRegistered(typeof(" + impl + "))");
            }

            if (checks.Count > 0) {
                writer.AppendLine(indent + "if (" + string.Join(" || ", checks) + ") {");
                writer.AppendLine(indent + "    " + assignment);
                writer.AppendLine(indent + "}");
                return;
            }
        }

        writer.AppendLine(indent + assignment);
    }

    private static void WriteAlternative(
        CodeWriter writer,
        ScopePlan plan,
        ScopeGraph graph,
        ScopePlan.Slot slot,
        string indent) {
        // One if / switch branch of the installer ran: the implementation that got into the builder is built, with
        // its own [Inject]. An if without else registers nothing when its branch does not run: the field stays
        // null, the scope still builds, and only what depends on it fails (RequireAlternative).
        for (var m = 0; m < slot.GroupMembers.Count; m++) {
            var member = plan.Slots[slot.GroupMembers[m]];
            writer.AppendLine(indent + (m == 0 ? "" : "else ") + "if (request.IsRegistered(typeof(" + member.ImplementationType + "))) {");
            writer.AppendLine(indent + "    var alternative = " +
                              ArgumentExpressions.NewExpression(plan, graph, member.ImplementationType, member.Registration, "Constructor") + ";");
            WriteConstructCall(writer, plan, graph, member, "alternative", indent + "    ");
            writer.AppendLine(indent + "    " + slot.FieldName + " = alternative;");
            writer.AppendLine(indent + "}");
        }
    }

    private static void WriteConstructCall(
        CodeWriter writer,
        ScopePlan plan,
        ScopeGraph graph,
        ScopePlan.Slot slot,
        string target,
        string indent) {
        if (string.IsNullOrEmpty(target))
            return;

        var args = ArgumentExpressions.Arguments(plan, graph, slot.Registration, "Construct");
        if (args == null)
            return;
        writer.AppendLine(indent + ArgumentExpressions.ConstructCall(slot.Registration, target, args) + ";");
    }
}
