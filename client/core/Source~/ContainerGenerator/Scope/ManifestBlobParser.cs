using System;
using System.Collections.Generic;
using System.Globalization;

namespace ContainerGenerator; 
internal static class ManifestBlobParser {
    public static void ParseBlob(
        GraphMethod method,
        string blob,
        List<string> implementations,
        List<string> services,
        string assemblyName) {
        var lines = (blob ?? "").Replace("\r", "").Split('\n');

        // A manifest that is not read loses the registrations of the installer without a word.
        if (lines[0] != ManifestBlobFormat.BlobVersion)
            throw new InvalidOperationException(
                "The manifest of '" + method.Id + "' in assembly '" + assemblyName + "' has version '" + lines[0] +
                "', this generator reads '" + ManifestBlobFormat.BlobVersion + "': rebuild that assembly with this generator.");

        var index = 1;
        if (index < lines.Length && lines[index].StartsWith("parent:", StringComparison.Ordinal)) {
            method.SetParentId(lines[index].Substring("parent:".Length));
            method.SetParentHint(method.ParentId);
            index++;
        }

        if (index < lines.Length && lines[index].StartsWith("calls:", StringComparison.Ordinal)) {
            var raw = lines[index].Substring("calls:".Length);
            if (string.IsNullOrEmpty(raw) == false) {
                var parts = raw.Split(',');
                for (var i = 0; i < parts.Length; i++)
                    method.CallOrdinals.Add(ParseInt(parts[i], "calls", method, assemblyName));
            }

            index++;
        }

        if (index < lines.Length && lines[index].StartsWith("return:", StringComparison.Ordinal)) {
            method.SetReturnedOrdinal(ParseInt(lines[index].Substring("return:".Length), "return", method, assemblyName));
            index++;
        }

        if (index < lines.Length && lines[index].StartsWith("calltypes:", StringComparison.Ordinal)) {
            SplitCallField(method.CallTypeArguments, lines[index].Substring("calltypes:".Length), "calltypes", method, assemblyName);
            index++;
        }

        if (index < lines.Length && lines[index].StartsWith("callas:", StringComparison.Ordinal)) {
            SplitCallField(method.CallAsServices, lines[index].Substring("callas:".Length), "callas", method, assemblyName);
            index++;
        }

        if (index < lines.Length && lines[index].StartsWith("callholes:", StringComparison.Ordinal)) {
            SplitCallField(method.CallHoles, lines[index].Substring("callholes:".Length), "callholes", method, assemblyName);
            index++;
        }

        if (index < lines.Length && lines[index].StartsWith("callparams:", StringComparison.Ordinal)) {
            SplitCallField(method.CallParameters, lines[index].Substring("callparams:".Length), "callparams", method, assemblyName);
            index++;
        }

        var serviceCursor = 0;
        var implementationCursor = 0;
        while (index < lines.Length) {
            var line = lines[index];
            index++;
            if (string.IsNullOrEmpty(line))
                continue;

            var fields = ManifestBlobFormat.SplitFields(line);
            if (fields.Length != 15)
                throw new InvalidOperationException(
                    "The manifest of '" + method.Id + "' in assembly '" + assemblyName + "' has a broken registration: " + line);

            var serviceCount = ParseInt(fields[4], "serviceCount", method, assemblyName);
            var armCount = ParseInt(fields[5], "armCount", method, assemblyName);
            if (serviceCount < 0 || armCount < 0)
                throw new InvalidOperationException(
                    "The manifest of '" + method.Id + "' in assembly '" + assemblyName + "' has negative counts: " + line);
            var implementation = ManifestBlobFormat.Unescape(fields[10]);
            if (string.IsNullOrEmpty(implementation) && implementationCursor < implementations.Count)
                implementation = implementations[implementationCursor];
            // The array has typeof(void) for what typeof cannot write (a switch has no implementation of its own).
            if (implementation == ManifestBlobFormat.VoidSentinel || implementation == "void")
                implementation = "";
            implementationCursor++;

            var registration = new GraphRegistration {
                Kind = ManifestBlobFormat.Unescape(fields[0]),
                Lifetime = ManifestBlobFormat.Unescape(fields[1]),
                Origin = ManifestBlobFormat.Unescape(fields[2]),
                Ordinal = ParseInt(fields[3], "ordinal", method, assemblyName),
                Hole = ManifestBlobFormat.Unescape(fields[6]),
                Source = ManifestBlobFormat.Unescape(fields[7]),
                File = ManifestBlobFormat.Unescape(fields[8]),
                Line = ParseInt(fields[9], "line", method, assemblyName),
                ImplementationType = implementation,
                TypeMap = ManifestBlobFormat.Unescape(fields[11]),
                BranchPath = ManifestBlobFormat.Unescape(fields[13]),
            };

            var maps = ManifestBlobFormat.Unescape(fields[12]).Split(';');
            for (var m = 0; m < maps.Length; m++)
                registration.ServiceMaps.Add(maps[m]);

            var parameterTypes = ManifestBlobFormat.Unescape(fields[14]);
            if (string.IsNullOrEmpty(parameterTypes) == false)
                registration.ParameterTypes.AddRange(parameterTypes.Split(';'));

            if (serviceCursor + serviceCount > services.Count)
                throw new InvalidOperationException(
                    "The manifest of '" + method.Id + "' in assembly '" + assemblyName + "' expects " + serviceCount +
                    " service(s) at cursor " + serviceCursor + ", but only " + services.Count + " exist.");

            for (var s = 0; s < serviceCount; s++) {
                var service = services[serviceCursor];
                serviceCursor++;
                if (service == ManifestBlobFormat.VoidSentinel)
                    service = "";
                if (string.IsNullOrEmpty(service) == false)
                    registration.ServiceTypes.Add(service);
            }

            for (var a = 0; a < armCount; a++) {
                if (index >= lines.Length)
                    throw new InvalidOperationException(
                        "The manifest of '" + method.Id + "' in assembly '" + assemblyName + "' is truncated: expected " +
                        armCount + " switch arm(s), got " + a + ".");

                var armLine = lines[index];
                index++;
                var armFields = ManifestBlobFormat.SplitFields(armLine);
                if (armFields.Length != 4)
                    throw new InvalidOperationException(
                        "The manifest of '" + method.Id + "' in assembly '" + assemblyName + "' has a broken switch arm: " + armLine);

                var arm = new GraphSwitchArm {
                    Discriminant = ManifestBlobFormat.Unescape(armFields[0]),
                    ImplementationType = ManifestBlobFormat.Unescape(armFields[1]),
                };
                arm.SetParameter(
                    ManifestBlobFormat.Unescape(armFields[2]),
                    ManifestBlobFormat.Unescape(armFields[3]));
                registration.Arms.Add(arm);
            }

            method.Registrations.Add(registration);
        }
    }

    private static int ParseInt(string value, string field, GraphMethod method, string assemblyName) {
        var unescaped = ManifestBlobFormat.Unescape(value);
        if (int.TryParse(unescaped, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed))
            return parsed;
        throw new InvalidOperationException(
            "The manifest of '" + method.Id + "' in assembly '" + assemblyName + "' has an invalid integer '" +
            unescaped + "' in " + field + ".");
    }

    private static void SplitCallField(
        List<string> target,
        string raw,
        string field,
        GraphMethod method,
        string assemblyName) {
        if (string.IsNullOrEmpty(raw))
            return;
        var parts = ManifestBlobFormat.SplitFields(raw);
        if (method.Calls.Count > 0 && parts.Length != method.Calls.Count)
            throw new InvalidOperationException(
                "The manifest of '" + method.Id + "' in assembly '" + assemblyName + "' has " + parts.Length +
                " " + field + " entry(s), expected " + method.Calls.Count + ".");
        for (var i = 0; i < parts.Length; i++)
            target.Add(ManifestBlobFormat.Unescape(parts[i]));
    }
}
