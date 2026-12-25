using System;
using System.Collections.Generic;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace ContainerGenerator; 
internal sealed class InvocationWalker {
    private readonly GraphRelevance _graphRelevance;
    private readonly InstallerClassifier _installerClassifier;
    private readonly RegistrationHandlers _registrationHandlers;
    private readonly SourceMethods _sourceMethods;
    private readonly IGraphWalk _walk;
    private readonly WalkDiagnostics _walkDiagnostics;

    public InvocationWalker(GraphRelevance graphRelevance, InstallerClassifier installerClassifier, RegistrationHandlers registrationHandlers, SourceMethods sourceMethods, IGraphWalk walk, WalkDiagnostics walkDiagnostics) {
        _graphRelevance = graphRelevance;
        _installerClassifier = installerClassifier;
        _registrationHandlers = registrationHandlers;
        _sourceMethods = sourceMethods;
        _walk = walk;
        _walkDiagnostics = walkDiagnostics;
    }

    public void WalkInvocation(WalkState state, InvocationExpressionSyntax invocation) {
        var symbol = Bind(state.Model.GetSymbolInfo(invocation));
        var name = symbol != null ? symbol.OriginalDefinition.Name : WalkSyntax.MethodName(invocation);

        foreach (var argument in invocation.ArgumentList.Arguments) {
            var value = WalkSyntax.Unwrap(argument.Expression);
            if (value is SimpleLambdaExpressionSyntax || value is ParenthesizedLambdaExpressionSyntax || value is AnonymousMethodExpressionSyntax)
                _walk.WalkLambda(state, value);
        }

        var primitive = Primitives.Of(symbol, name);

        if (primitive == PrimitiveKind.Register) {
            _registrationHandlers.HandleRegister(state, invocation, symbol);
            return;
        }

        if (primitive == PrimitiveKind.RegisterInstance) {
            _registrationHandlers.HandleRegisterInstance(state, invocation, symbol);
            return;
        }

        if (primitive == PrimitiveKind.RegisterComponent) {
            _registrationHandlers.HandleRegisterComponent(state, invocation, symbol);
            return;
        }

        if (primitive == PrimitiveKind.As) {
            _registrationHandlers.HandleAs(state, invocation, symbol);
            return;
        }

        if (primitive == PrimitiveKind.AsSelf) {
            _registrationHandlers.HandleAsSelf(state, invocation);
            return;
        }

        if (primitive == PrimitiveKind.AsSelfResolvable) {
            _walk.WalkReceiver(state, invocation);
            return;
        }

        if (primitive == PrimitiveKind.WithParameter) {
            _registrationHandlers.HandleWithParameter(state, invocation, symbol);
            return;
        }

        if (primitive == PrimitiveKind.WithScopeLifetime) {
            _registrationHandlers.HandleWithScopeLifetime(state, invocation);
            return;
        }

        if (primitive == PrimitiveKind.Inject) {
            _registrationHandlers.HandleInject(state, invocation);
            return;
        }

        if (primitive == PrimitiveKind.Injectable) {
            _registrationHandlers.HandleInjectable(state, invocation, symbol);
            return;
        }

        if (primitive == PrimitiveKind.Instantiate) {
            _registrationHandlers.HandleInstantiate(state, invocation);
            return;
        }

        if (primitive == PrimitiveKind.SceneServices) {
            _registrationHandlers.HandleSceneServices(state, invocation);
            return;
        }

        // A load of content for the scope registers nothing: the walk only goes through its arguments.
        if (primitive == PrimitiveKind.Content || IsBenign(name)) {
            _walk.WalkReceiver(state, invocation);
            foreach (var argument in invocation.ArgumentList.Arguments)
                _walk.WalkExpression(state, argument.Expression, allowUnknown: true);
            return;
        }

        if (symbol != null && symbol.MethodKind == MethodKind.LocalFunction) {
            var localRef = _sourceMethods.LocalSyntax(symbol.OriginalDefinition);
            if (localRef != null && localRef.GetSyntax() is LocalFunctionStatementSyntax localSyntax) {
                WalkLocalFunction(state, invocation, symbol, localSyntax);
                return;
            }
        }

        if (symbol == null && IsAddInstaller(name, state, invocation)) {
            _walk.WalkReceiver(state, invocation);
            AddCall(state, name, null);
            return;
        }

        if (symbol != null && InstallerClassifier.IsPrimitiveBuilder(symbol) == false &&
            (_installerClassifier.IsInstaller(symbol) || IsAddInstaller(name, state, invocation))) {
            _walk.WalkReceiver(state, invocation);
            var callee = _walk.WalkMethod(symbol, false, linkToContainer: false);
            AddCall(state, callee.Id, symbol);
            state.SetLastRegistration(null);
            return;
        }

        if (symbol != null && HasSyntax(symbol) == false && _graphRelevance.ReceiverIsGraphRelevant(state, invocation)) {
            AddCall(state, MethodIds.Of(InstallerClassifier.Normalize(symbol)), symbol);
            return;
        }

        if (_graphRelevance.ReceiverIsGraphRelevant(state, invocation) == false) {
            _walk.WalkReceiver(state, invocation);
            return;
        }

        if (symbol == null) {
            _walkDiagnostics.Error(state, invocation, "unresolved invocation '" + invocation.ToString() + "'", GraphDescriptors.UnresolvedInstaller);
            return;
        }

        _walkDiagnostics.Error(state, invocation, "invocation '" + name + "'");
    }

    // A private installer called from the harvest copy of its class (HarvestQualifier) is the single inaccessible
    // candidate: compiled code never has one.
    private static IMethodSymbol? Bind(SymbolInfo info) {
        if (info.Symbol != null)
            return info.Symbol as IMethodSymbol;
        if (info.CandidateReason == CandidateReason.Inaccessible && info.CandidateSymbols.Length == 1)
            return info.CandidateSymbols[0] as IMethodSymbol;
        return null;
    }

    private bool IsAddInstaller(string name, WalkState state, InvocationExpressionSyntax invocation) {
        if (name.StartsWith("Add", StringComparison.Ordinal) == false)
            return false;
        return _graphRelevance.ReceiverIsGraphRelevant(state, invocation);
    }

    private static void AddCall(WalkState state, string id, IMethodSymbol? constructed) {
        if (string.IsNullOrEmpty(id))
            return;

        var typeArgs = TypeSubstitution.EncodeTypeArgs(constructed);
        state.Result.AddCall(id, state.TakeOrdinal(), typeArgs);
        state.SetLastCall(state.Result.Calls.Count - 1);
    }

    private void WalkLocalFunction(
        WalkState state,
        InvocationExpressionSyntax invocation,
        IMethodSymbol symbol,
        LocalFunctionStatementSyntax localSyntax) {
        var key = symbol.OriginalDefinition;
        if (state.ActiveLocalFunctions.Add(key) == false) {
            _walkDiagnostics.ReportCycle(invocation, MethodIds.Of(key) + " -> " + MethodIds.Of(key));
            return;
        }

        _walk.MarkInlinedLocal(key);

        var savedLocals = new Dictionary<string, WalkLocal?>(StringComparer.Ordinal);
        var addedTainted = new List<string>();
        var savedSubstitution = new Dictionary<ITypeParameterSymbol, ITypeSymbol?>(SymbolEqualityComparer.Default);

        try {
            var definition = symbol.OriginalDefinition;
            for (var i = 0; i < definition.TypeParameters.Length && i < symbol.TypeArguments.Length; i++) {
                var tp = definition.TypeParameters[i];
                savedSubstitution[tp] = state.Substitution.TryGetValue(tp, out var prev) ? prev : null;
                state.Substitution[tp] = symbol.TypeArguments[i];
            }

            foreach (var parameter in symbol.Parameters) {
                savedLocals[parameter.Name] = state.Locals.TryGetValue(parameter.Name, out var prev) ? prev : null;
                var local = new WalkLocal {
                    Name = parameter.Name,
                    Type = parameter.Type,
                    IsBuilder = _installerClassifier.IsBuilderLike(parameter.Type),
                };
                var arg = WalkSyntax.FindArgument(invocation, parameter, symbol);
                if (arg != null) {
                    var expr = WalkSyntax.Unwrap(arg.Expression);
                    if (expr is IdentifierNameSyntax id && state.Locals.TryGetValue(id.Identifier.Text, out var argLocal)) {
                        if (argLocal.Registration != null)
                            local.SetRegistration(argLocal.Registration);
                        if (argLocal.ReturnedCallIndex >= 0)
                            local.SetReturnedCall(argLocal.ReturnedCallIndex);
                        if (argLocal.IsBuilder)
                            local.MarkBuilder();
                    }
                    else {
                        _walk.WalkExpression(state, arg.Expression, allowUnknown: true);
                    }
                }

                state.Locals[parameter.Name] = local;
                if (local.IsBuilder && state.TaintedBuilder.Add(parameter.Name))
                    addedTainted.Add(parameter.Name);
            }

            if (localSyntax.Body != null)
                _walk.WalkStatement(state, localSyntax.Body);
            else if (localSyntax.ExpressionBody != null)
                _walk.WalkExpression(state, localSyntax.ExpressionBody.Expression);

            if (_installerClassifier.IsRegistrationLike(symbol.ReturnType) == false)
                state.SetLastRegistration(null);
        }
        finally {
            state.ActiveLocalFunctions.Remove(key);
            foreach (var pair in savedLocals) {
                if (pair.Value == null)
                    state.Locals.Remove(pair.Key);
                else
                    state.Locals[pair.Key] = pair.Value;
            }

            for (var i = 0; i < addedTainted.Count; i++)
                state.TaintedBuilder.Remove(addedTainted[i]);

            foreach (var pair in savedSubstitution) {
                if (pair.Value == null)
                    state.Substitution.Remove(pair.Key);
                else
                    state.Substitution[pair.Key] = pair.Value;
            }
        }
    }

    private bool HasSyntax(IMethodSymbol method) {
        return _sourceMethods.LocalSyntax(method.OriginalDefinition) != null;
    }

    private static bool IsBenign(string name) {
        switch (name) {
            case "Measure":
            case "Scope":
            case "Start":
            case "Stop":
            case "Dispose":
            case "LoadPrefabGroup":
            case "RequestPrefabGroup":
            case "RequestSpriteGroup":
            case "LoadSpriteGroup":
            case "LoadAssetGroup":
            case "RequestAssetGroup":
            case "FindOrLoadScene":
            case "FindOrLoadSceneWithServices":
            case "WhenAll":
            case "GetComponent":
            case "SetActive":
            case "EnsureLoaded":
            case "NoAwait":
            case "Advise":
            case "KeepAlive":
            case "MoveToModules":
            case "GetType":
            case "ToString":
            case "Equals":
            case "GetHashCode":
                return true;
            default:
                return false;
        }
    }
}
