using System;

namespace ContainerGenerator; 
internal sealed class ParameterModel : IEquatable<ParameterModel> {
    public ParameterModel(string typeFullName, string name) {
        TypeFullName = typeFullName;
        Name = name;
    }

    public string TypeFullName { get; }
    public string Name { get; }

    public bool Equals(ParameterModel? other) {
        return other != null && TypeFullName == other.TypeFullName && Name == other.Name;
    }

    public override bool Equals(object? obj) {
        return Equals(obj as ParameterModel);
    }

    public override int GetHashCode() {
        return HashCodes.Combine(HashCodes.Of(TypeFullName), HashCodes.Of(Name));
    }
}
