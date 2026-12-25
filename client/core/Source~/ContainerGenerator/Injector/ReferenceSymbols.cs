using Microsoft.CodeAnalysis;

namespace ContainerGenerator; 
internal sealed class ReferenceSymbols {
    private ReferenceSymbols(
        INamedTypeSymbol container,
        INamedTypeSymbol? unityObject,
        INamedTypeSymbol? runtimeInitialize,
        INamedTypeSymbol? graphRootAttribute,
        INamedTypeSymbol? scopeParentAttribute,
        INamedTypeSymbol? scopeBuilder,
        INamedTypeSymbol? entityBuilder,
        INamedTypeSymbol? builder,
        INamedTypeSymbol? serviceRegistration,
        INamedTypeSymbol? containerRegistry,
        INamedTypeSymbol? entityComponent,
        INamedTypeSymbol? sceneService,
        INamedTypeSymbol? injectAttribute,
        INamedTypeSymbol? serviceLifetime,
        INamedTypeSymbol? entityScopeLoader,
        INamedTypeSymbol? entityScopeLoaderClass,
        INamedTypeSymbol? uniTask) {
        Container = container;
        UnityObject = unityObject;
        RuntimeInitialize = runtimeInitialize;
        GraphRootAttribute = graphRootAttribute;
        ScopeParentAttribute = scopeParentAttribute;
        ScopeBuilder = scopeBuilder;
        EntityBuilder = entityBuilder;
        Builder = builder;
        ServiceRegistration = serviceRegistration;
        ContainerRegistry = containerRegistry;
        EntityComponent = entityComponent;
        SceneService = sceneService;
        InjectAttribute = injectAttribute;
        ServiceLifetime = serviceLifetime;
        EntityScopeLoader = entityScopeLoader;
        EntityScopeLoaderClass = entityScopeLoaderClass;
        UniTask = uniTask;
    }

    public INamedTypeSymbol Container { get; }
    public INamedTypeSymbol? UnityObject { get; }
    public INamedTypeSymbol? RuntimeInitialize { get; }
    public INamedTypeSymbol? GraphRootAttribute { get; }
    public INamedTypeSymbol? ScopeParentAttribute { get; }
    public INamedTypeSymbol? ScopeBuilder { get; }
    public INamedTypeSymbol? EntityBuilder { get; }
    public INamedTypeSymbol? Builder { get; }
    public INamedTypeSymbol? ServiceRegistration { get; }
    public INamedTypeSymbol? ContainerRegistry { get; }
    public INamedTypeSymbol? EntityComponent { get; }
    public INamedTypeSymbol? SceneService { get; }
    public INamedTypeSymbol? InjectAttribute { get; }
    public INamedTypeSymbol? ServiceLifetime { get; }
    public INamedTypeSymbol? EntityScopeLoader { get; }
    public INamedTypeSymbol? EntityScopeLoaderClass { get; }
    public INamedTypeSymbol? UniTask { get; }

    // An assembly without Internal.IContainer does not use the container: the generator has nothing to do there.
    public static ReferenceSymbols? Create(Compilation compilation) {
        var container = compilation.GetTypeByMetadataName("Internal.IContainer");
        if (container == null)
            return null;

        return new ReferenceSymbols(
            container,
            compilation.GetTypeByMetadataName("UnityEngine.Object"),
            compilation.GetTypeByMetadataName("UnityEngine.RuntimeInitializeOnLoadMethodAttribute"),
            compilation.GetTypeByMetadataName("Internal.ContainerGraphRootAttribute"),
            compilation.GetTypeByMetadataName("Internal.ContainerScopeParentAttribute"),
            compilation.GetTypeByMetadataName("Internal.IScopeBuilder"),
            compilation.GetTypeByMetadataName("Internal.IEntityBuilder"),
            compilation.GetTypeByMetadataName("Internal.IBuilder"),
            compilation.GetTypeByMetadataName("Internal.IServiceRegistration"),
            compilation.GetTypeByMetadataName("Internal.IContainerRegistry"),
            compilation.GetTypeByMetadataName("Internal.IEntityComponent"),
            compilation.GetTypeByMetadataName("Internal.ISceneService"),
            compilation.GetTypeByMetadataName("Internal.InjectAttribute"),
            compilation.GetTypeByMetadataName("Internal.ServiceLifetime"),
            compilation.GetTypeByMetadataName("Internal.IEntityScopeLoader"),
            compilation.GetTypeByMetadataName("Internal.EntityScopeLoader"),
            compilation.GetTypeByMetadataName("Cysharp.Threading.Tasks.UniTask"));
    }

    public static bool Matches(ITypeSymbol? type, INamedTypeSymbol? expected, string fallbackName) {
        if (type == null)
            return false;
        if (expected != null) {
            if (SymbolEqualityComparer.Default.Equals(type.OriginalDefinition, expected) || type.Implements(expected))
                return true;
            return type.TypeKind == TypeKind.Error && type.Name == fallbackName;
        }

        return type.Name == fallbackName;
    }
}
