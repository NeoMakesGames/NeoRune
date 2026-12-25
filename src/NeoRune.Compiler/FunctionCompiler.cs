using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;
using NeoRune.Assets;
using UAssetAPI.Kismet.Bytecode;
using UAssetAPI.Kismet.Bytecode.Expressions;
using UAssetAPI.UnrealTypes;
using S = NeoRune.Assets.ScriptBuilder;

namespace NeoRune.Compiler;

/// <summary>Lowers one C# method body (Roslyn IOperation tree) to Kismet bytecode.</summary>
sealed class FunctionCompiler
{
    readonly ClassCompiler cls;
    readonly MethodPlan plan;
    readonly FunctionBuilder fn;
    readonly ScriptBuilder s;
    readonly Symbols sym;
    readonly PackageBuilder pkg;
    readonly Dictionary<ISymbol, LocalVar> locals = new(SymbolEqualityComparer.Default);
    readonly Stack<(Label Break, Label Continue)> loops = new();
    readonly Label returnLabel;
    int temps;
    bool failed;

    public FunctionCompiler(ClassCompiler cls, MethodPlan plan)
    {
        this.cls = cls; this.plan = plan;
        fn = plan.Builder; s = fn.Script; sym = cls.Symbols; pkg = cls.Blueprint.Package;
        returnLabel = s.NewLabel("return");
        foreach (var (param, name, type, isOut) in plan.Params)
            locals[param] = new LocalVar(name, type, fn.Index, isOut);
        if (plan.Coroutine)
            foreach (var (param, name, type) in plan.CoroutineParams)
                locals[param] = new LocalVar(name, type, fn.Index, Member: cls.Blueprint.ClassIndex);
    }

    /// <summary>A new local; in a coroutine a variable of the class, so it keeps its value between the steps.</summary>
    LocalVar NewLocal(string baseName, UType type)
    {
        baseName = ClassCompiler.SafeName(baseName);
        if (plan is { Coroutine: true })
        {
            var hoisted = $"{plan.Name}__{baseName}";
            for (int i = 2; cls.Blueprint.TryGetVariable(hoisted, out _); i++) hoisted = $"{plan.Name}__{baseName}_{i}";
            cls.Blueprint.AddVariable(hoisted, type);
            return new LocalVar(hoisted, type, fn.Index, Member: cls.Blueprint.ClassIndex);
        }
        var name = baseName;
        for (int i = 2; fn.HasLocal(name); i++) name = $"{baseName}_{i}";
        fn.AddLocal(name, type);
        return new LocalVar(name, type, fn.Index);
    }

    static CompileError Error(IOperation? op, string message) => new(message, op?.Syntax.GetLocation());

    public void CompileBody(IOperation? body, IEnumerable<IOperation>? prelude = null, IReadOnlyList<IMethodSymbol>? startup = null, IReadOnlyList<IOperation>? staticInits = null)
    {
        // Profiling builds: the time when the function started (its end adds the time and a call to its counters).
        var profiled = cls.Mod.ProfileIndex(plan.Method);
        LocalVar? started = profiled != null ? AsLocal(PreciseTime()) : null;
        // Static initializers run once per game session: the flag is on the class default object, like the statics.
        if (staticInits is { Count: > 0 })
        {
            var ready = StaticVar(ModCompiler.StaticsReady, UType.Bool);
            var done = s.NewLabel("statics");
            s.JumpIfNot(CallMath("UKismetMathLibrary", "Not_PreBool", ready.Expr(s)), done);
            Store(ready, S.Bool(true));
            foreach (var init in staticInits) Statement(init);
            s.Mark(done);
        }
        foreach (var first in startup ?? Array.Empty<IMethodSymbol>())
        {
            var target = cls.Callable(first, null!);
            s.Emit(new EX_LocalFinalFunction { StackNode = target.Index!, Parameters = new KismetExpression[] { new EX_Self() } });
        }
        if (prelude != null) foreach (var p in prelude) Statement(p);
        if (plan.Coroutine && body != null) CoroutineDispatch(body);
        if (body != null) Statement(body);
        s.Mark(returnLabel);
        if (plan.Coroutine)
        {
            // Finished (or yield break): not running any more.
            Store(CoroutineState(plan), S.Int(0));
            s.Mark(suspendLabel!);
        }
        if (profiled is { } index && started != null)
        {
            var calls = StaticVar($"Counters_C{index}", UType.Int);
            var seconds = StaticVar($"Counters_T{index}", UType.Double);
            Store(calls, CallMath("UKismetMathLibrary", "Add_IntInt", calls.Expr(s), S.Int(1)));
            Store(seconds, CallMath("UKismetMathLibrary", "Add_DoubleDouble", seconds.Expr(s),
                CallMath("UKismetMathLibrary", "Subtract_DoubleDouble", Read(PreciseTime()), started.Expr(s))));
        }
        if (failed) throw CompileError.Reported();
    }

    // =================================================================== locals & temps

    LocalVar DeclareLocal(ILocalSymbol local, IOperation at)
    {
        if (locals.TryGetValue(local, out var existing)) return existing;
        var type = sym.Map(local.Type) ?? throw Error(at, $"type '{local.Type}' has no Unreal equivalent");
        return locals[local] = NewLocal(local.Name, type);
    }

    LocalVar Temp(UType type) => NewLocal($"__tmp{temps++}", type);

    /// <summary>A local holding the default value of a struct type (never written), used to reset struct temps.</summary>
    LocalVar ZeroOf(UType.Struct t)
    {
        var name = "__zero_" + t.StructPath.Split('.')[^1];
        if (!fn.HasLocal(name)) fn.AddLocal(name, t);
        return new LocalVar(name, t, fn.Index);
    }

    // =================================================================== statements

    void Statement(IOperation op)
    {
        switch (op)
        {
            case IBlockOperation b:
                // Report every bad statement, not just the first one.
                foreach (var st in b.Operations)
                {
                    try { Statement(st); }
                    catch (CompileError e) { cls.Mod.Report(e); failed = true; }
                }
                break;
            case IVariableDeclarationGroupOperation g:
                foreach (var decl in g.Declarations)
                    foreach (var d in decl.Declarators)
                    {
                        var v = DeclareLocal(d.Symbol, d);
                        var init = d.Initializer?.Value ?? decl.Initializer?.Value;
                        if (init != null) Assign(v, init);
                    }
                break;
            // A local function becomes a function of the class, like a method (also when only named, e.g. by a timer).
            case ILocalFunctionOperation lf:
                CheckNoCaptures(lf.Symbol, lf.Body ?? lf.IgnoredBody!);
                cls.Callable(lf.Symbol, lf);
                break;
            case IExpressionStatementOperation e:
                Effect(e.Operation);
                break;
            case IConditionalOperation c:
            {
                var elseL = s.NewLabel("else"); var endL = s.NewLabel("endif");
                Branch(c.Condition, elseL);
                Statement(c.WhenTrue);
                if (c.WhenFalse != null) { s.Jump(endL); s.Mark(elseL); Statement(c.WhenFalse); s.Mark(endL); }
                else s.Mark(elseL);
                break;
            }
            case IWhileLoopOperation w:
            {
                var top = s.NewLabel("loop"); var cont = s.NewLabel("continue"); var end = s.NewLabel("endloop");
                loops.Push((end, cont));
                if (w.ConditionIsTop)
                {
                    s.Mark(top); s.Mark(cont);
                    if (w.Condition != null) Branch(w.Condition, end, w.ConditionIsUntil);
                    Statement(w.Body);
                    s.Jump(top);
                }
                else
                {
                    s.Mark(top);
                    Statement(w.Body);
                    s.Mark(cont);
                    if (w.Condition != null) { var cond = Bool(w.Condition, w.ConditionIsUntil); s.JumpIfNot(cond, end); }
                    s.Jump(top);
                }
                s.Mark(end);
                loops.Pop();
                break;
            }
            case IForLoopOperation f:
            {
                foreach (var b in f.Before) Statement(b);
                var top = s.NewLabel("for"); var cont = s.NewLabel("continue"); var end = s.NewLabel("endfor");
                loops.Push((end, cont));
                s.Mark(top);
                if (f.Condition != null) Branch(f.Condition, end);
                Statement(f.Body);
                s.Mark(cont);
                foreach (var a in f.AtLoopBottom) Statement(a);
                s.Jump(top);
                s.Mark(end);
                loops.Pop();
                break;
            }
            case IForEachLoopOperation fe: ForEach(fe); break;
            case IBranchOperation br:
                if (loops.Count == 0) throw Error(op, "break/continue outside a loop");
                if (br.BranchKind == BranchKind.Break) s.Jump(loops.Peek().Break);
                else if (br.BranchKind == BranchKind.Continue) s.Jump(loops.Peek().Continue);
                else throw Error(op, "goto is not supported");
                break;
            case IReturnOperation { Kind: OperationKind.YieldReturn } yr: Yield(yr); break;
            case IReturnOperation { Kind: OperationKind.YieldBreak }: s.Jump(returnLabel); break;
            case IReturnOperation r:
                if (r.ReturnedValue != null)
                {
                    var rv = plan.ReturnName ?? throw Error(op, "return value in a void function");
                    Assign(new LocalVar(rv, plan.ReturnType!, fn.Index, true), r.ReturnedValue);
                }
                s.Jump(returnLabel);
                break;
            case ISwitchOperation sw: Switch(sw); break;
            case IEmptyOperation: break;
            case IFieldInitializerOperation fi:
                foreach (var f in fi.InitializedFields) Assign((Var)Member(f, null, fi), fi.Value);
                break;
            case IPropertyInitializerOperation pi:
                foreach (var p in pi.InitializedProperties) Assign(StaticMember(p) ?? cls.Field(p) ?? throw Error(pi, "unsupported property initializer"), pi.Value);
                break;
            case ILabeledOperation l when l.Operation != null: Statement(l.Operation); break;
            case IThrowOperation: throw Error(op, "exceptions are not supported in Blueprint bytecode");
            case ITryOperation: throw Error(op, "try/catch is not supported in Blueprint bytecode");
            case ILockOperation or IUsingOperation: throw Error(op, $"'{op.Syntax}' is not supported");
            default:
                throw Error(op, $"unsupported statement ({op.Kind})");
        }
    }

    /// <summary>Jumps to target when cond is false (or true when invert).</summary>
    void Branch(IOperation cond, Label target, bool invert = false) => s.JumpIfNot(Bool(cond, invert), target);

    KismetExpression Bool(IOperation cond, bool invert = false)
    {
        var v = Read(Lower(cond));
        return invert ? CallMath(LibFn("UKismetMathLibrary", "Not_PreBool"), v) : v;
    }

    void Switch(ISwitchOperation sw)
    {
        var value = AsVar(Lower(sw.Value));
        var end = s.NewLabel("endswitch");
        loops.Push((end, loops.Count > 0 ? loops.Peek().Continue : end));
        var bodies = sw.Cases.Select(_ => s.NewLabel("case")).ToList();
        Label? defaultLabel = null;
        for (int i = 0; i < sw.Cases.Length; i++)
            foreach (var clause in sw.Cases[i].Clauses)
            {
                if (clause is IDefaultCaseClauseOperation) { defaultLabel = bodies[i]; continue; }
                var next = s.NewLabel("next");
                switch (clause)
                {
                    case ISingleValueCaseClauseOperation single:
                        s.JumpIfNot(Read(Compare(BinaryOperatorKind.Equals, value, Lower(single.Value), clause)), next);
                        break;
                    // case > 5: / case Foo f when f.X > 0:
                    case IPatternCaseClauseOperation pc:
                        s.JumpIfNot(Read(Pattern(value, pc.Pattern, clause)), next);
                        if (pc.Guard != null) s.JumpIfNot(Read(Lower(pc.Guard)), next);
                        break;
                    default: throw Error(clause, "this case label is not supported");
                }
                s.Jump(bodies[i]);
                s.Mark(next);
            }
        s.Jump(defaultLabel ?? end);
        for (int i = 0; i < sw.Cases.Length; i++)
        {
            s.Mark(bodies[i]);
            foreach (var st in sw.Cases[i].Body) Statement(st);
        }
        s.Mark(end);
        loops.Pop();
    }

    /// <summary>
    /// foreach over a List walks it by index. A HashSet is copied to an array first (Set_ToArray), a Dictionary to a key
    /// array and a value array (Map_Keys/Map_Values, which list the pairs in the same order), so changing the collection
    /// inside the loop is allowed and doesn't affect the iteration.
    /// </summary>
    void ForEach(IForEachLoopOperation fe)
    {
        var coll = Lower(fe.Collection is IConversionOperation conv ? conv.Operand : fe.Collection);
        Var list;
        LocalVar? values = null;
        switch (coll.Type)
        {
            case UType.Array: list = AsVar(coll); break;
            case UType.Set set:
                list = CopyToArray("Set_ToArray", AsVar(coll), set.Element);
                break;
            case UType.Map map:
                var mapVar = AsVar(coll);
                list = CopyToArray("Map_Keys", mapVar, map.Key);
                values = CopyToArray("Map_Values", mapVar, map.Value);
                break;
            default: throw Error(fe, "foreach is supported over List<T>, HashSet<T> and Dictionary<K,V>");
        }
        var index = Temp(UType.Int);
        var count = Temp(UType.Int);
        s.Emit(s.Let(UType.Int, index.Expr(s), S.Int(0), index.Pointer(s)));
        Effect(ArrayCall("Array_Length", list, count, Array.Empty<KismetExpression>()), count);
        LocalVar item, value = null!;
        if (values != null) (item, value) = DeclarePair(fe.LoopControlVariable, (UType.Map)coll.Type, fe);
        else item = fe.LoopControlVariable is IVariableDeclaratorOperation d ? DeclareLocal(d.Symbol, d)
            : throw Error(fe, "unsupported foreach variable (deconstruction works over Dictionary only)");
        var top = s.NewLabel("foreach"); var cont = s.NewLabel("continue"); var end = s.NewLabel("endforeach");
        loops.Push((end, cont));
        s.Mark(top);
        s.JumpIfNot(CallMath(LibFn("UKismetMathLibrary", "Less_IntInt"), index.Expr(s), count.Expr(s)), end);
        Effect(ArrayCall("Array_Get", list, null, new[] { index.Expr(s), item.Expr(s) }), null);
        if (values != null) Effect(ArrayCall("Array_Get", values, null, new[] { index.Expr(s), value.Expr(s) }), null);
        Statement(fe.Body);
        s.Mark(cont);
        s.Emit(s.Let(UType.Int, index.Expr(s), CallMath(LibFn("UKismetMathLibrary", "Add_IntInt"), index.Expr(s), S.Int(1)), index.Pointer(s)));
        s.Jump(top);
        s.Mark(end);
        loops.Pop();
    }

    /// <summary>Calls a Map_Keys/Map_Values/Set_ToArray-style function into a new array temp.</summary>
    LocalVar CopyToArray(string fnName, Var container, UType element)
    {
        var result = Temp(new UType.Array(element));
        s.Emit(fnName.StartsWith("Set_") ? SetCall(fnName, container, null, new[] { result.Expr(s) })
            : MapCall(fnName, container, null, new[] { result.Expr(s) }));
        return result;
    }

    /// <summary>KeyValuePair locals of a foreach over a Dictionary: their .Key and .Value read these two locals.</summary>
    readonly Dictionary<ISymbol, (LocalVar Key, LocalVar Value)> pairs = new(SymbolEqualityComparer.Default);

    /// <summary>The key and value locals for "foreach (var pair in map)", "foreach (var (k, v) in map)" or "foreach ((var k, var v) in map)".</summary>
    (LocalVar Key, LocalVar Value) DeclarePair(IOperation control, UType.Map map, IOperation at)
    {
        if (control is IVariableDeclaratorOperation d)
        {
            var key = NamedTemp($"{d.Symbol.Name}_Key", map.Key);
            var value = NamedTemp($"{d.Symbol.Name}_Value", map.Value);
            pairs[d.Symbol] = (key, value);
            return (key, value);
        }
        var tuple = control is IDeclarationExpressionOperation { Expression: ITupleOperation t } ? t : control as ITupleOperation;
        if (tuple is not { Elements.Length: 2 }) throw Error(at, "use 'foreach (var pair in map)' or 'foreach (var (key, value) in map)'");
        LocalVar Element(IOperation e, UType type) => e switch
        {
            IDeclarationExpressionOperation { Expression: ILocalReferenceOperation l } => DeclareLocal(l.Local, e),
            ILocalReferenceOperation l => locals.TryGetValue(l.Local, out var lv) ? lv : DeclareLocal(l.Local, e),
            IDiscardOperation => Temp(type),
            _ => throw Error(e, "each part of the deconstruction must be a new variable or _"),
        };
        return (Element(tuple.Elements[0], map.Key), Element(tuple.Elements[1], map.Value));
    }

    LocalVar NamedTemp(string baseName, UType type) => NewLocal(baseName, type);

    /// <summary>Evaluates an expression for its side effects only.</summary>
    void Effect(IOperation op)
    {
        switch (op)
        {
            case ISimpleAssignmentOperation a: AssignTo(a.Target, a.Value); return;
            case ICompoundAssignmentOperation ca when IsAccessorProperty(ca.Target, out var pa):
            {
                var current = GetAccessor(pa);
                SetAccessor(pa, Binary(ca.OperatorKind, current, Lower(ca.Value), current.Type, ca));
                return;
            }
            case IIncrementOrDecrementOperation inc when IsAccessorProperty(inc.Target, out var pi):
            {
                var current = AsVar(GetAccessor(pi));
                SetAccessor(pi, Step(current, inc.Kind == OperationKind.Increment, inc));
                return;
            }
            // list[i] += 1: read the element, then set it (the read is a copy).
            case ICompoundAssignmentOperation ca when IsElement(ca.Target):
            {
                var current = Lower(ca.Target);
                SetElement(ca.Target, Binary(ca.OperatorKind, current, Lower(ca.Value), current.Type, ca));
                return;
            }
            case IIncrementOrDecrementOperation inc when IsElement(inc.Target):
            {
                var current = AsVar(Lower(inc.Target));
                SetElement(inc.Target, Step(current, inc.Kind == OperationKind.Increment, inc));
                return;
            }
            case ICompoundAssignmentOperation ca:
            {
                var target = LowerTarget(ca.Target);
                Store(target, Read(Binary(ca.OperatorKind, target, Lower(ca.Value), target.Type, ca)));
                return;
            }
            case IIncrementOrDecrementOperation inc:
            {
                var target = LowerTarget(inc.Target);
                Store(target, Read(Step(target, inc.Kind == OperationKind.Increment, inc)));
                return;
            }
            case IInvocationOperation inv: Invoke(inv, wantResult: false); return;
            case IEventAssignmentOperation ev: EventAssign(ev); return;
            case IConditionalAccessOperation ca: ConditionalAccess(ca, wantValue: false); return;
            case IDiscardOperation: return;
            default:
                var v = Lower(op);
                if (v is RValue r && r.Expr is EX_CallMath or EX_FinalFunction or EX_VirtualFunction or EX_Context) s.Emit(r.Expr);
                return;
        }
    }

    // =================================================================== assignment

    void AssignTo(IOperation targetOp, IOperation valueOp)
    {
        if (IsAccessorProperty(targetOp, out var accessor)) { SetAccessor(accessor, Lower(valueOp)); return; }
        if (IsElement(targetOp)) { SetElement(targetOp, Lower(valueOp)); return; }
        Assign(LowerTarget(targetOp), valueOp);
    }

    /// <summary>list[i], dict[k] or array[i]: read with a call into a temp, so changing one is a call too (SetElement).</summary>
    static bool IsElement(IOperation op) => op is IPropertyReferenceOperation { Property.IsIndexer: true } or IArrayElementReferenceOperation;

    (IOperation Collection, IOperation Key) ElementParts(IOperation op) => op switch
    {
        IPropertyReferenceOperation p => (p.Instance!, p.Arguments[0].Value),
        IArrayElementReferenceOperation a when a.Indices.Length == 1 => (a.ArrayReference, a.Indices[0]),
        _ => throw Error(op, "only one-dimensional indexing is supported"),
    };

    /// <summary>list[i] = v, array[i] = v and dict[k] = v are calls, not stores.</summary>
    void SetElement(IOperation targetOp, Value value)
    {
        var (collOp, keyOp) = ElementParts(targetOp);
        var coll = AsVar(Lower(collOp));
        var keyType = coll.Type is UType.Map mk ? mk.Key : UType.Int;
        var key = RefSafe(Coerce(Lower(keyOp), keyType, keyOp), keyType);
        if (coll.Type is UType.Array arr)
            Effect(ArrayCall("Array_Set", coll, null, new[] { key, RefSafe(Coerce(value, arr.Inner, targetOp), arr.Inner), S.Bool(false) }), null);
        else if (coll.Type is UType.Map map)
            Effect(MapCall("Map_Add", coll, null, new[] { key, RefSafe(Coerce(value, map.Value, targetOp), map.Value) }), null);
        else throw Error(targetOp, "unsupported indexer");
    }

    void Assign(Var target, IOperation valueOp)
    {
        // new List<T> { ... } / new FStruct { ... } initialize the target in place.
        if (valueOp is IObjectCreationOperation oc && TryInitialize(target, oc)) return;
        if (valueOp is IConversionOperation { Operand: IObjectCreationOperation oc2 } && TryInitialize(target, oc2)) return;
        if (valueOp is ICollectionExpressionOperation ce && target.Type is UType.Array ca)
        {
            s.Emit(new EX_SetArray { AssigningProperty = target.Expr(s), Elements = ce.Elements.Select(e => Coerce(Lower(e), ca.Inner, e)).ToArray() });
            return;
        }
        Store(target, Coerce(Lower(valueOp), target.Type, valueOp));
    }

    bool TryInitialize(Var target, IObjectCreationOperation oc)
    {
        switch (target.Type)
        {
            case UType.Array arr:
            {
                var elems = new List<KismetExpression>();
                if (oc.Initializer != null)
                    foreach (var init in oc.Initializer.Initializers)
                        elems.Add(init is IInvocationOperation add && add.Arguments.Length == 1
                            ? Coerce(Lower(add.Arguments[0].Value), arr.Inner, add) : throw Error(init, "unsupported collection initializer"));
                s.Emit(new EX_SetArray { AssigningProperty = target.Expr(s), Elements = elems.ToArray() });
                return true;
            }
            case UType.Map:
                s.Emit(new EX_SetMap { MapProperty = target.Expr(s), Elements = Array.Empty<KismetExpression>() });
                if (oc.Initializer?.Initializers.Length > 0) throw Error(oc, "dictionary initializers are not supported; call Add");
                return true;
            case UType.Set:
                s.Emit(new EX_SetSet { SetProperty = target.Expr(s), Elements = Array.Empty<KismetExpression>() });
                if (oc.Initializer?.Initializers.Length > 0) throw Error(oc, "set initializers are not supported; call Add");
                return true;
            case UType.Struct st when oc.Constructor is { IsImplicitlyDeclared: false } ctor && Symbols.IsModStruct(ctor.ContainingType):
            {
                // new P(x, y): the constructor fills a fresh value (so its arguments can still read the target), then it's stored.
                var built = Temp(st);
                Store(built, ZeroOf(st).Expr(s));
                var plan = cls.Callable(ctor, oc);
                var args = new List<KismetExpression> { built.Expr(s) };
                for (int i = 1; i < plan.Params.Count; i++)
                {
                    var (_, _, type, isOut) = plan.Params[i];
                    var value = oc.Arguments.First(a => a.Parameter?.Ordinal == i - 1).Value;
                    args.Add(isOut ? AsVarForOut(value, type).Expr(s) : Coerce(Lower(value), type, value));
                }
                CallSource(ctor, plan, null, args, wantResult: false);
                foreach (var init in oc.Initializer?.Initializers ?? ImmutableEmpty)
                {
                    if (init is not ISimpleAssignmentOperation { Target: IFieldReferenceOperation or IPropertyReferenceOperation } a)
                        throw Error(init, "unsupported struct initializer");
                    Assign(StructField(built, (a.Target as IMemberReferenceOperation)!.Member, init), a.Value);
                }
                Store(target, built.Expr(s));
                return true;
            }
            case UType.Struct st:
                Store(target, ZeroOf(st).Expr(s));
                foreach (var init in oc.Initializer?.Initializers ?? ImmutableEmpty)
                {
                    if (init is not ISimpleAssignmentOperation { Target: IFieldReferenceOperation or IPropertyReferenceOperation } a)
                        throw Error(init, "unsupported struct initializer");
                    var member = (a.Target as IMemberReferenceOperation)!.Member;
                    Assign(StructField(target, member, init), a.Value);
                }
                return true;
        }
        return false;
    }

    static readonly System.Collections.Immutable.ImmutableArray<IOperation> ImmutableEmpty = System.Collections.Immutable.ImmutableArray<IOperation>.Empty;

    void Store(Var target, KismetExpression value) => s.Emit(s.Let(target.Type, target.Expr(s), value, target.Pointer(s)));

    // =================================================================== expressions

    KismetExpression Read(Value v) => v switch
    {
        RValue r => r.Expr,
        Var var => var.Expr(s),
        _ => throw new InvalidOperationException(),
    };

    Var AsVar(Value v)
    {
        if (v is Var var) return var;
        var t = Temp(v.Type);
        Store(t, Read(v));
        return t;
    }

    /// <summary>Lowers an expression that must denote a variable.</summary>
    Var LowerTarget(IOperation op) => Lower(op) as Var ?? throw Error(op, "expression is not assignable");

    Value Lower(IOperation op)
    {
        if (op.ConstantValue.HasValue && (op.Type != null || op.ConstantValue.Value == null) && op is not IConversionOperation { Operand.ConstantValue.HasValue: false })
            return Constant(op.ConstantValue.Value, op.Type, op);
        switch (op)
        {
            case IParenthesizedOperation p: return Lower(p.Operand);
            case ILocalReferenceOperation l:
                return locals.TryGetValue(l.Local, out var lv) ? lv : DeclareLocal(l.Local, op);
            case IParameterReferenceOperation pr:
                return locals.TryGetValue(pr.Parameter, out var pv) ? pv : throw Error(op, $"unknown parameter {pr.Parameter.Name}");
            case IDeclarationExpressionOperation de when de.Expression is ILocalReferenceOperation dl:
                return DeclareLocal(dl.Local, op);
            // this inside a struct method: the struct it was called on (its __self parameter).
            case IInstanceReferenceOperation when ClassCompiler.IsStructMethod(plan.Method) && locals.TryGetValue(plan.Method.ContainingType, out var structSelf):
                return structSelf;
            case IInstanceReferenceOperation:
                return new RValue(S.Self(), new UType.Object(cls.ClassPath));
            case IFieldReferenceOperation f: return Member(f.Field, f.Instance, op);
            case IEventReferenceOperation er: return EventVar(er);
            case IPropertyReferenceOperation p: return Property(p);
            case IArrayElementReferenceOperation: return Indexer(op);
            case IArrayCreationOperation ac: return ArrayCreation(ac);
            case ISwitchExpressionOperation se: return SwitchExpression(se);
            case IInvocationOperation inv: return Invoke(inv, wantResult: true) ?? throw Error(op, "call has no value");
            case IConversionOperation c: return Convert(c);
            case IBinaryOperation b: return BinaryOp(b);
            case IUnaryOperation u: return Unary(u);
            case ISimpleAssignmentOperation a:
            {
                var t = LowerTarget(a.Target);
                Assign(t, a.Value);
                return t;
            }
            case ICompoundAssignmentOperation or IIncrementOrDecrementOperation when op is not IIncrementOrDecrementOperation { IsPostfix: true }:
            {
                Effect(op);
                return LowerTarget(op is ICompoundAssignmentOperation ca ? ca.Target : ((IIncrementOrDecrementOperation)op).Target);
            }
            case IIncrementOrDecrementOperation post:
            {
                var target = LowerTarget(post.Target);
                var old = Temp(target.Type);
                Store(old, target.Expr(s));
                Store(target, Read(Step(old, post.Kind == OperationKind.Increment, post)));
                return old;
            }
            case IConditionalOperation c when c.WhenFalse != null:
            {
                var type = sym.Map(c.Type) ?? throw Error(op, "unsupported conditional type");
                var result = Temp(type);
                var elseL = s.NewLabel("else"); var endL = s.NewLabel("endif");
                Branch(c.Condition, elseL);
                Assign(result, c.WhenTrue); s.Jump(endL);
                s.Mark(elseL); Assign(result, c.WhenFalse); s.Mark(endL);
                return result;
            }
            case IInterpolatedStringOperation istr:
            {
                KismetExpression? acc = null;
                foreach (var part in istr.Parts)
                {
                    var piece = part switch
                    {
                        IInterpolatedStringTextOperation t => Read(Lower(t.Text)),
                        IInterpolationOperation i => Interpolation(i),
                        _ => throw Error(part, "unsupported interpolation"),
                    };
                    acc = acc == null ? piece : CallMath(LibFn("UKismetStringLibrary", "Concat_StrStr"), acc, piece);
                }
                return new RValue(acc ?? S.Str(""), UType.String);
            }
            case IIsPatternOperation ip: return IsPattern(ip);
            case IConditionalAccessOperation ca: return ConditionalAccess(ca, wantValue: true)!;
            case IConditionalAccessInstanceOperation:
                return conditionalInstances.Count > 0 ? conditionalInstances.Peek() : throw Error(op, "?. without a receiver");
            case IIsTypeOperation it:
            {
                if (it.TypeOperand.TypeKind == TypeKind.Interface && sym.ClassPath(it.TypeOperand) is { } iface)
                    return new RValue(Implements(Read(Lower(it.ValueOperand)), iface), UType.Bool);
                var target = ClassImport(it.TypeOperand, op);
                var cast = new EX_DynamicCast { ClassPtr = s.Ref(target), Target = Read(Lower(it.ValueOperand)) };
                return new RValue(CallMath(LibFn("UKismetSystemLibrary", "IsValid"), cast), UType.Bool);
            }
            case IObjectCreationOperation oc:
            {
                var type = sym.Map(oc.Type) ?? throw Error(op, $"cannot create '{oc.Type}': use the SDK spawn helpers for game objects");
                var t = Temp(type);
                if (!TryInitialize(t, oc)) throw Error(op, $"cannot create '{oc.Type}' here");
                return t;
            }
            case IDelegateCreationOperation dc: return DelegateValue(dc);
            case IDefaultValueOperation dv:
                return Default(sym.Map(dv.Type) ?? throw Error(op, "unsupported default"), op);
            case INameOfOperation n: return Constant(n.ConstantValue.Value, n.Type!, op);
            case ICoalesceOperation co:
            {
                var type = sym.Map(co.Type) ?? throw Error(op, "unsupported ?? type");
                var result = Temp(type);
                Store(result, Coerce(Lower(co.Value), type, co.Value));
                var isNull = IsNull(result, co);
                // Collections, strings, structs: never null, so the fallback never runs (a?.List ?? new() is a's list or empty).
                if (isNull is RValue { Expr: EX_False }) return result;
                var end = s.NewLabel("coalesce");
                s.JumpIfNot(Read(isNull), end);
                Assign(result, co.WhenNull);
                s.Mark(end);
                return result;
            }
            case ITypeOfOperation:
                throw Error(op, "use Unreal.ClassOf<T>() instead of typeof");
            case IAnonymousFunctionOperation:
                throw Error(op, "lambdas can only be used as delegates (event handlers, delegate parameters)");
            case IAwaitOperation:
                throw Error(op, "async/await is not supported: use timers");
            default:
                throw Error(op, $"unsupported expression ({op.Kind}): {op.Syntax}");
        }
    }

    Value Default(UType type, IOperation at) => type switch
    {
        UType.Struct st => ZeroOf(st),
        UType.Object or UType.Class or UType.Interface or UType.WeakObject => new RValue(S.NoObject(), type),
        UType.Prim p => Constant(p.Kind switch { "BoolProperty" => false, "StrProperty" => "", _ => 0 }, null, at, type),
        UType.Enum => new RValue(S.Byte(0), type),
        _ => new RValue(Read(Temp(type)), type),
    };

    Value Constant(object? value, ITypeSymbol? csType, IOperation at, UType? forced = null)
    {
        var type = forced ?? (csType != null ? sym.Map(csType) : null);
        if (value == null)
        {
            if (type is UType.Object or UType.Class or UType.Interface or null) return new RValue(S.NoObject(), type ?? new UType.Object("/Script/CoreUObject.Object"));
            if (type == UType.String) return new RValue(S.Str(""), type);
            throw Error(at, $"null is not a valid {type}");
        }
        if (type is UType.Enum) return new RValue(S.Byte(System.Convert.ToByte(value)), type);
        if (type == UType.Name) return new RValue(s.NameConst((string)value), type);
        if (type == UType.Text) return new RValue(CallMath(LibFn("UKismetTextLibrary", "Conv_StringToText"), S.Str((string)value)), type);
        return type switch
        {
            UType.Prim { Kind: "BoolProperty" } => new RValue(S.Bool(System.Convert.ToBoolean(value)), type),
            UType.Prim { Kind: "ByteProperty" } => new RValue(S.Byte(System.Convert.ToByte(value)), type),
            UType.Prim { Kind: "IntProperty" } => new RValue(S.Int(System.Convert.ToInt32(value)), type),
            UType.Prim { Kind: "Int64Property" } => new RValue(S.Int64(System.Convert.ToInt64(value)), type),
            UType.Prim { Kind: "UInt64Property" } => new RValue(new EX_UInt64Const { Value = System.Convert.ToUInt64(value) }, type),
            UType.Prim { Kind: "FloatProperty" } => new RValue(S.Float(System.Convert.ToSingle(value)), type),
            UType.Prim { Kind: "DoubleProperty" } => new RValue(S.Double(System.Convert.ToDouble(value)), type),
            UType.Prim { Kind: "StrProperty" } => new RValue(S.Str(System.Convert.ToString(value, System.Globalization.CultureInfo.InvariantCulture)!), type),
            _ => throw Error(at, $"constants of type {type} are not supported"),
        };
    }

    // ------------------------------------------------------------------- members

    /// <summary>A variable of ModActor's class default object (static fields).</summary>
    Var StaticVar(string name, UType type)
    {
        if (cls.Type.Name == "ModActor" && cls.ClassPath == cls.Mod.ModActorClassPath)
            return new ObjectMember(s.Object(cls.Blueprint.CdoIndex), name, type, cls.Blueprint.ClassIndex);
        return new ObjectMember(s.Object(pkg.ImportDefaultObject(cls.Mod.ModActorClassPath)), name, type, pkg.ImportClass(cls.Mod.ModActorClassPath));
    }

    Var? StaticMember(ISymbol member) =>
        cls.Mod.Statics.TryGetValue(member.OriginalDefinition, out var st) ? StaticVar(st.Name, st.Type) : null;

    Value Member(IFieldSymbol field, IOperation? instance, IOperation at)
    {
        if (StaticMember(field) is { } staticVar) return staticVar;
        if (field.IsConst) return Constant(field.ConstantValue, field.Type, at);
        if (field.ContainingType.TypeKind == TypeKind.Enum) return Constant(field.ConstantValue, field.Type, at);
        if (field.ContainingType.TypeKind == TypeKind.Struct && sym.Property(field) != null)
            return StructField(AsVar(Lower(instance!)), field, at);
        if (cls.Field(field) is { } own) // a variable of a generated class
        {
            if (instance is null or IInstanceReferenceOperation) return own;
            return new ObjectMember(Read(Lower(instance)), own.Name, own.Type, cls.ImportOwnerOf(field));
        }
        if (field.IsStatic) throw Error(at, "static fields are not supported (Blueprints have no static state): use a field on the mod actor");
        throw Error(at, $"field '{field}' is not available in Blueprint");
    }

    Var StructField(Var structVar, ISymbol member, IOperation at)
    {
        var p = sym.Property(member) ?? throw Error(at, $"'{member}' is not a struct property");
        return new StructMember(structVar, p.Name, p.Type, pkg.ImportStruct(p.Owner));
    }

    Value Property(IPropertyReferenceOperation p)
    {
        var prop = p.Property;
        if (prop.IsIndexer) return Indexer(p);
        // Intrinsic properties (FName.None, List.Count, string.Length ...)
        if (Symbols.IntrinsicId(prop) is { } id) return Intrinsic(id, p, p.Instance, Array.Empty<IOperation>());
        if (prop.ContainingType.SpecialType == SpecialType.System_Array && prop.Name == "Length")
            return CollectionValue("Array_Length", AsVar(Lower(p.Instance!)), UType.Int, p);
        if (prop.ContainingType.OriginalDefinition is { } def)
        {
            if (SymbolEqualityComparer.Default.Equals(def, sym.List) && prop.Name == "Count")
                return CollectionValue("Array_Length", AsVar(Lower(p.Instance!)), UType.Int, p);
            if (SymbolEqualityComparer.Default.Equals(def, sym.Dictionary) && prop.Name == "Count")
                return CollectionValue("Map_Length", AsVar(Lower(p.Instance!)), UType.Int, p);
            // map.Keys / map.Values: a copy as an array (usable in foreach, and wherever a List is read).
            if (SymbolEqualityComparer.Default.Equals(def, sym.Dictionary) && prop.Name is "Keys" or "Values")
            {
                var map = AsVar(Lower(p.Instance!));
                var mt = (UType.Map)map.Type;
                return prop.Name == "Keys" ? CopyToArray("Map_Keys", map, mt.Key) : CopyToArray("Map_Values", map, mt.Value);
            }
            if (def.ToDisplayString() == "System.Collections.Generic.KeyValuePair<TKey, TValue>")
            {
                if (p.Instance is ILocalReferenceOperation l && pairs.TryGetValue(l.Local, out var pair) && prop.Name is "Key" or "Value")
                    return prop.Name == "Key" ? pair.Key : pair.Value;
                throw Error(p, "KeyValuePair is only available as the variable of a foreach over a Dictionary (pair.Key, pair.Value)");
            }
            if (SymbolEqualityComparer.Default.Equals(def, sym.HashSet) && prop.Name == "Count")
                return CollectionValue("Set_Length", AsVar(Lower(p.Instance!)), UType.Int, p);
            if (def.SpecialType == SpecialType.System_String && prop.Name == "Length")
                return new RValue(CallMath(LibFn("UKismetStringLibrary", "Len"), Read(Lower(p.Instance!))), UType.Int);
        }
        if (prop.ContainingType.TypeKind == TypeKind.Struct && sym.Property(prop) != null)
            return StructField(AsVar(Lower(p.Instance!)), prop, p);
        if (sym.Property(prop) is { } bound)
        {
            var owner = pkg.ImportClass(bound.Owner);
            if (p.Instance is null or IInstanceReferenceOperation) return new SelfMember(bound.Name, bound.Type, owner);
            return new ObjectMember(Read(Lower(p.Instance)), bound.Name, bound.Type, owner);
        }
        if (StaticMember(prop) is { } staticProp) return staticProp;
        if (cls.Field(prop) is { } own)
        {
            if (p.Instance is null or IInstanceReferenceOperation) return own;
            return new ObjectMember(Read(Lower(p.Instance)), own.Name, own.Type, cls.ImportOwnerOf(prop));
        }
        if (IsAccessorProperty(p, out var accessor)) return GetAccessor(accessor);
        throw Error(p, $"property '{prop}' is not available in Blueprint");
    }

    Value Indexer(IOperation p)
    {
        var (collOp, keyOp) = ElementParts(p);
        var coll = AsVar(Lower(collOp));
        switch (coll.Type)
        {
            case UType.Array arr:
            {
                var item = Temp(arr.Inner);
                Effect(ArrayCall("Array_Get", coll, null, new[] { Coerce(Lower(keyOp), UType.Int, keyOp), item.Expr(s) }), null);
                return item;
            }
            case UType.Map map:
            {
                var item = Temp(map.Value);
                var found = Temp(UType.Bool);
                Effect(MapCall("Map_Find", coll, found, new[] { RefSafe(Coerce(Lower(keyOp), map.Key, keyOp), map.Key), item.Expr(s) }), found);
                return item;
            }
        }
        if (coll.Type == UType.String) throw Error(p, "string indexing is not supported; use Substring");
        throw Error(p, "unsupported indexer");
    }

    /// <summary>x switch { pattern when guard => value, ... }: the arms are tried in order; no match gives the default value.</summary>
    Value SwitchExpression(ISwitchExpressionOperation se)
    {
        var value = AsVar(Lower(se.Value));
        var type = sym.Map(se.Type!) ?? throw Error(se, $"'{se.Type}' has no Unreal equivalent");
        var result = Temp(type);
        Store(result, Read(Default(type, se)));
        var end = s.NewLabel("endswitchx");
        foreach (var arm in se.Arms)
        {
            var next = s.NewLabel("arm");
            s.JumpIfNot(Read(Pattern(value, arm.Pattern, arm)), next);
            if (arm.Guard != null) s.JumpIfNot(Read(Lower(arm.Guard)), next);
            Store(result, Coerce(Lower(arm.Value), type, arm.Value));
            s.Jump(end);
            s.Mark(next);
        }
        s.Mark(end);
        return result;
    }

    /// <summary>new[] { a, b }, new T[] { ... } and new T[n] (n default values).</summary>
    Value ArrayCreation(IArrayCreationOperation ac)
    {
        var type = sym.Map(ac.Type) as UType.Array ?? throw Error(ac, $"arrays of '{ac.Type}' have no Unreal equivalent");
        var result = Temp(type);
        if (ac.Initializer != null)
            s.Emit(new EX_SetArray { AssigningProperty = result.Expr(s), Elements = ac.Initializer.ElementValues.Select(e => Coerce(Lower(e), type.Inner, e)).ToArray() });
        else if (ac.DimensionSizes.Length == 1)
        {
            // A temp keeps its value between loop iterations: clear it so every element is the default again.
            Effect(ArrayCall("Array_Clear", result, null, Array.Empty<KismetExpression>()), null);
            Effect(ArrayCall("Array_Resize", result, null, new[] { RefSafe(Coerce(Lower(ac.DimensionSizes[0]), UType.Int, ac), UType.Int) }), null);
        }
        else throw Error(ac, "only one-dimensional arrays are supported");
        return result;
    }

    // ------------------------------------------------------------------- calls

    UFunctionInfo LibFn(string className, string name)
    {
        var info = cls.Library(className, name);
        return info ?? throw new CompileError($"{className}.{name} was not found in the game bindings", null);
    }

    FPackageIndex Import(UFunctionInfo f) => pkg.ImportFunction(f.Path);

    KismetExpression CallMath(UFunctionInfo f, params KismetExpression[] args) => s.CallMath(Import(f), RefSafeArgs(f, args));

    /// <summary>
    /// Native thunks read by-reference parameters (const T&amp;, out, ref) through the VM's "most recent
    /// property address", which nested calls leave pointing at their own arguments. Like UE's compiler,
    /// pass such arguments as variables: anything else is first stored in a temporary.
    /// </summary>
    KismetExpression[] RefSafeArgs(UFunctionInfo f, KismetExpression[] args)
    {
        if (f.HasWildcards) return args; // container element args are made safe by the collection helpers
        var inputs = f.Inputs.ToList();
        for (int i = 0; i < args.Length && i < inputs.Count; i++)
            if ((inputs[i].Flags & (UParam.CPF_ReferenceParm | UParam.CPF_OutParm)) != 0)
                args[i] = RefSafe(args[i], inputs[i].Type);
        return args;
    }

    /// <summary>Returns x when the VM can take its address safely, else stores it in a temp of the given type.</summary>
    KismetExpression RefSafe(KismetExpression x, UType type)
    {
        bool safe = x is EX_LocalVariable or EX_LocalOutVariable or EX_InstanceVariable or EX_StructMemberContext
            or EX_IntConst or EX_ByteConst or EX_FloatConst or EX_DoubleConst or EX_Int64Const or EX_UInt64Const
            or EX_StringConst or EX_UnicodeStringConst or EX_NameConst or EX_True or EX_False or EX_NoObject or EX_ObjectConst or EX_Self
            || x is EX_Context { ContextExpression: EX_InstanceVariable };
        if (safe) return x;
        var t = Temp(type);
        Store(t, x);
        return t.Expr(s);
    }

    KismetExpression CallMath(string lib, string fnName, params KismetExpression[] args) => CallMath(LibFn(lib, fnName), args);

    /// <summary>Emits or returns a call; when the function returns something and wantResult, returns its value.</summary>
    Value? Invoke(IInvocationOperation inv, bool wantResult)
    {
        var m = inv.TargetMethod;
        if (Symbols.IntrinsicId(m) is { } id) return Intrinsic(id, inv, inv.Instance, inv.Arguments.OrderBy(a => a.Parameter?.Ordinal ?? 0).Select(a => a.Value).ToList(), wantResult);
        if (CollectionMethod(inv, wantResult, out var collResult)) return collResult;
        if (LinqCall(inv) is { } linq) return linq;
        if (StringMethod(inv) is { } str) return str;
        if (ParseMethod(inv) is { } parsed) return parsed;
        if (m.ContainingType.SpecialType == SpecialType.System_Object || m.Name == "ToString" && inv.Arguments.Length == 0 && inv.Instance != null)
        {
            if (m.Name == "ToString") return new RValue(ToStringExpr(Lower(inv.Instance!), inv), UType.String);
        }
        if (m.ContainingType.ToDisplayString() == "System.Math") return MathCall(inv);
        if (m.MethodKind == MethodKind.DelegateInvoke) return RaiseEvent(inv);

        // A method of a Blueprint interface the mod declares: a message to whatever object it is.
        if (m.ContainingType.TypeKind == TypeKind.Interface && Symbols.IsSource(m.ContainingType) && Symbols.ClassPathAttr(m.ContainingType) == null
            && sym.ClassPath(m.ContainingType) is { } interfacePath)
            return CallInterface(m, inv, interfacePath);
        // base.M() of a method of the mod's own classes: M's own body, never the override that called it.
        if (inv.Instance is IInstanceReferenceOperation && !inv.IsVirtual && Symbols.IsSource(m.ContainingType) && cls.BasePlan(m) is { } basePlan)
            return CallSource(m, inv, wantResult, basePlan);
        // Game function (including base.Event() calls into the parent implementation)?
        if (sym.Function(m) is { } bound) return CallBound(bound, inv, wantResult);
        // Mod source method (including overrides of game events)
        if (Symbols.IsSource(m.ContainingType)) return CallSource(m, inv, wantResult);
        throw Error(inv, $"'{m.ToDisplayString()}' cannot be called from a mod (not an Unreal function)");
    }

    UFunctionInfo? FindBound(IMethodSymbol m)
    {
        for (var x = m; x != null; x = x.OverriddenMethod)
            if (sym.Function(x) is { } f) return f;
        return null;
    }

    /// <summary>
    /// Calls a function of a Blueprint interface on an object, like Blueprint's interface message: when the object
    /// implements the interface its function of that name runs, otherwise nothing happens (and the result is the default).
    /// </summary>
    Value? CallInterface(IMethodSymbol m, IInvocationOperation inv, string interfacePath)
    {
        var held = Temp(new UType.Object("/Script/CoreUObject.Object"));
        Store(held, inv.Instance is null or IInstanceReferenceOperation ? new EX_Self() : Read(Lower(inv.Instance)));
        var args = new List<KismetExpression>();
        foreach (var p in m.Parameters)
        {
            var type = sym.Map(p.Type) ?? throw Error(inv, $"parameter type '{p.Type}' has no Unreal equivalent");
            var arg = inv.Arguments.First(a => a.Parameter?.Ordinal == p.Ordinal).Value;
            args.Add(Coerce(Lower(arg), type, arg));
        }
        var retType = m.ReturnsVoid ? null : sym.Map(m.ReturnType) ?? throw Error(inv, $"return type '{m.ReturnType}' has no Unreal equivalent");
        var result = retType != null ? Temp(retType) : null;
        var skip = s.NewLabel("notimplemented");
        s.JumpIfNot(Implements(held.Expr(s), interfacePath), skip);
        var ret = retType != null ? new UParam("ReturnValue", retType, UParam.CPF_ReturnParm | UParam.CPF_OutParm | UParam.CPF_Parm) : null;
        var call = Ctx(held.Expr(s), new EX_VirtualFunction { VirtualFunctionName = pkg.Name(m.Name), Parameters = args.ToArray() }, ret);
        var value = Finish(call, retType, true, contextual: true);
        if (result != null && value != null) Store(result, Read(value));
        s.Mark(skip);
        return result;
    }

    Value? CallBound(UFunctionInfo f, IInvocationOperation inv, bool wantResult)
    {
        if (f.ScriptOnly && (f.Return != null || f.Inputs.Any(p => p.IsOut)))
            throw Error(inv, $"{f.Path} is implemented in AngelScript and {(f.Return != null ? "returns a value" : "has out parameters")}: " +
                "mods can only call AngelScript functions that return nothing. Read the value from a property instead");
        var args = new List<KismetExpression>();
        var inputs = f.Inputs.ToList();
        var csParams = inv.TargetMethod.Parameters;
        for (int i = 0; i < inputs.Count; i++)
        {
            var arg = inv.Arguments.FirstOrDefault(a => a.Parameter?.Ordinal == i);
            var param = inputs[i];
            if (arg == null || arg.ArgumentKind == ArgumentKind.DefaultValue && arg.Value is IDefaultValueOperation)
            {
                args.Add(param.IsOut ? Read(Temp(param.Type)) : Read(Default(param.Type, inv)));
                continue;
            }
            args.Add(param.IsOut ? AsVarForOut(arg.Value, param.Type).Expr(s) : Coerce(Lower(arg.Value), param.Type, arg.Value));
        }
        var safeArgs = RefSafeArgs(f, args.ToArray());
        args.Clear();
        args.AddRange(safeArgs);
        var target = inv.Instance;
        bool self = target is null or IInstanceReferenceOperation;
        bool parentCall = target is IInstanceReferenceOperation && !inv.IsVirtual;
        if (f.ScriptOnly)
        {
            var obj = f.IsStatic ? s.Object(pkg.ImportDefaultObject(f.OwnerPath)) : self ? new EX_Self() : Read(Lower(target!));
            CallScript(f, obj, args.ToArray());
            return null;
        }
        KismetExpression call;
        if (f.IsMathCall) call = CallMath(f, args.ToArray());
        else
        {
            KismetExpression inner = f.IsFinal || parentCall || f.IsStatic
                ? new EX_FinalFunction { StackNode = s.Ref(Import(f)), Parameters = args.ToArray() }
                : new EX_VirtualFunction { VirtualFunctionName = pkg.Name(f.Name), Parameters = args.ToArray() };
            if (f.IsStatic) call = Ctx(s.Object(pkg.ImportDefaultObject(f.OwnerPath)), inner, f.Return);
            else if (self) call = inner;
            else call = Ctx(Read(Lower(target!)), inner, f.Return);
        }
        return Finish(call, f.Return?.Type, wantResult, contextual: !f.IsMathCall && !self || f.IsStatic && !f.IsMathCall);
    }

    /// <summary>
    /// Calls a function implemented in AngelScript. The Kismet VM runs a non-native function's own bytecode, which an
    /// AngelScript function doesn't have (a direct call crashes); firing a delegate goes through ProcessEvent, which reaches
    /// AngelScript. So: bind a delegate to the object and the function's name, put it in a multicast delegate and fire that
    /// with the function itself as the signature. Nothing comes back, so only functions without results are allowed.
    /// </summary>
    void CallScript(UFunctionInfo f, KismetExpression obj, KismetExpression[] args) => CallThroughProcessEvent(f.Name, Import(f), obj, args);

    /// <summary>Calls an [Rpc] method through ProcessEvent (see <see cref="CallScript"/>).</summary>
    void SendRpc(string name, FPackageIndex function, KismetExpression obj, KismetExpression[] args) => CallThroughProcessEvent(name, function, obj, args);

    void CallThroughProcessEvent(string name, FPackageIndex function, KismetExpression obj, KismetExpression[] args)
    {
        // Any signature works for the temporaries: the call below gives the real one.
        const string anySignature = "/Script/UMG.OnButtonClickedEvent__DelegateSignature";
        var single = Temp(new UType.Delegate(anySignature));
        var multi = Temp(new UType.MulticastDelegate(anySignature));
        s.Emit(new EX_BindDelegate { FunctionName = pkg.Name(name), Delegate = single.Expr(s), ObjectTerm = obj });
        s.Emit(new EX_ClearMulticastDelegate { DelegateToClear = multi.Expr(s) });
        s.Emit(new EX_AddMulticastDelegate { Delegate = multi.Expr(s), DelegateToAdd = single.Expr(s) });
        s.Emit(new EX_CallMulticastDelegate { StackNode = s.Ref(function), Delegate = multi.Expr(s), Parameters = args });
    }

    LocalVar? pendingResult;

    /// <summary>Wraps a call in a context; when it returns a value, the result goes to a temp so the VM can clear it if the object is null.</summary>
    KismetExpression Ctx(KismetExpression obj, KismetExpression call, UParam? ret)
    {
        if (ret == null) return s.Context(obj, call);
        pendingResult = Temp(ret.Type);
        return s.Context(obj, call, pendingResult.Pointer(s));
    }

    Value? Finish(KismetExpression call, UType? retType, bool wantResult, bool contextual)
    {
        var pending = pendingResult; pendingResult = null;
        if (retType == null) { s.Emit(call); return null; }
        if (pending != null) { Store(pending, call); return pending; }
        if (!wantResult) { s.Emit(call); return null; }
        if (call is EX_CallMath) return new RValue(call, retType);
        var t = Temp(retType);
        Store(t, call);
        return t;
    }

    Var AsVarForOut(IOperation arg, UType type)
    {
        if (arg is IDiscardOperation) return Temp(type);
        var v = Lower(arg);
        if (v is Var var) return var;
        throw Error(arg, "out/ref arguments must be variables");
    }

    Value? CallSource(IMethodSymbol m, IInvocationOperation inv, bool wantResult, MethodPlan? target = null)
    {
        if (ClassCompiler.IsCoroutine(m.OriginalDefinition)) throw Error(inv, $"{m.Name} is a coroutine: run it with Coroutine.Start({m.Name}(...))");
        target ??= cls.Callable(m, inv);
        var args = new List<KismetExpression>();
        int skip = ClassCompiler.IsStructMethod(m.OriginalDefinition) ? 1 : 0;
        for (int i = skip; i < target.Params.Count; i++)
        {
            var (_, _, type, isOut) = target.Params[i];
            var value = inv.Arguments.First(a => a.Parameter?.Ordinal == i - skip).Value;
            args.Add(isOut ? AsVarForOut(value, type).Expr(s) : Coerce(Lower(value), type, value));
        }
        return CallSource(m, target, inv.Instance, args, wantResult);
    }

    /// <summary>Calls a function of the mod (a method, accessor, lambda or local function) with lowered arguments.</summary>
    Value? CallSource(IMethodSymbol m, MethodPlan target, IOperation? instance, List<KismetExpression> args, bool wantResult)
    {
        // A struct method is a function of this class: the struct goes first, by reference (a value that is not a variable is copied; without an instance, args already start with it).
        if (ClassCompiler.IsStructMethod(m.OriginalDefinition) && instance != null)
        {
            args.Insert(0, AsVar(Lower(instance)).Expr(s));
            instance = null;
        }
        bool self = m.IsStatic || instance is null or IInstanceReferenceOperation;
        if (target.Library)
        {
            // A function library's function: the world context goes last (this library function's own, else this object).
            args.Add(plan.Library ? new LocalVar("__WorldContext", new UType.Object("/Script/CoreUObject.Object"), fn.Index).Expr(s)
                : plan.Method.IsStatic ? S.NoObject() : new EX_Self());
            if (target.External)
            {
                // Another class's library: its static function, run on the library's class default object.
                UParam? libRet = target.ReturnType != null ? new UParam(target.ReturnName!, target.ReturnType, UParam.CPF_ReturnParm | UParam.CPF_OutParm | UParam.CPF_Parm) : null;
                var libCall = Ctx(s.Object(pkg.ImportDefaultObject(target.OwnerClassPath!)),
                    new EX_FinalFunction { StackNode = s.Ref(pkg.ImportFunction($"{target.OwnerClassPath}:{target.Name}")), Parameters = args.ToArray() }, libRet);
                return Finish(libCall, target.ReturnType, wantResult, true);
            }
        }
        if (Symbols.RpcFlags(m) != 0)
        {
            // An RPC goes through ProcessEvent, which sends it when the net flags say it runs elsewhere (the VM's direct
            // calls would just run it here).
            if (target.ByName) throw new CompileError($"[Rpc] {m.Name} is declared in an abstract class: declare it in the class that's replicated", m.Locations.FirstOrDefault());
            var signature = target.Index is { } own && !target.External ? own : pkg.ImportFunction($"{sym.ClassPath(m.ContainingType)}:{target.Name}");
            SendRpc(target.Name, signature, self ? new EX_Self() : Read(Lower(instance!)), args.ToArray());
            return null;
        }
        KismetExpression call;
        UParam? ret = target.ReturnType != null ? new UParam(target.ReturnName!, target.ReturnType, UParam.CPF_ReturnParm | UParam.CPF_OutParm | UParam.CPF_Parm) : null;
        if (self) call = target.Index is { } local && !target.External
            ? new EX_LocalFinalFunction { StackNode = local, Parameters = args.ToArray() }
            : new EX_LocalVirtualFunction { VirtualFunctionName = pkg.Name(target.Name), Parameters = args.ToArray() };
        else call = Ctx(Read(Lower(instance!)), target.ByName
            ? new EX_VirtualFunction { VirtualFunctionName = pkg.Name(target.Name), Parameters = args.ToArray() }
            : new EX_FinalFunction { StackNode = s.Ref(pkg.ImportFunction($"{sym.ClassPath(m.ContainingType)}:{target.Name}")), Parameters = args.ToArray() }, ret);
        return Finish(call, target.ReturnType, wantResult, !self);
    }

    // ------------------------------------------------------------------- properties with get/set bodies

    /// <summary>A property of the mod with accessor bodies: compiled as get_X/set_X functions instead of a variable.</summary>
    bool IsAccessorProperty(IOperation op, out IPropertyReferenceOperation pr)
    {
        pr = (op as IPropertyReferenceOperation)!;
        return pr is { Property.IsIndexer: false } && Symbols.IsSource(pr.Property.ContainingType)
            && sym.Property(pr.Property) == null && cls.Field(pr.Property) == null && StaticMember(pr.Property) == null;
    }

    Value GetAccessor(IPropertyReferenceOperation pr)
    {
        var get = pr.Property.GetMethod ?? throw Error(pr, $"property '{pr.Property.Name}' has no getter");
        return CallSource(get, cls.Callable(get, pr), pr.Instance, new(), wantResult: true)!;
    }

    void SetAccessor(IPropertyReferenceOperation pr, Value value)
    {
        var set = pr.Property.SetMethod ?? throw Error(pr, $"property '{pr.Property.Name}' has no setter");
        var target = cls.Callable(set, pr);
        CallSource(set, target, pr.Instance, new() { Coerce(value, target.Params[0].Type, pr) }, wantResult: false);
    }

    Value MathCall(IInvocationOperation inv)
    {
        var name = inv.TargetMethod.Name;
        var args = inv.Arguments.Select(a => Lower(a.Value)).ToList();
        var t = args[0].Type;
        string? fnName = (name, t == UType.Int ? "int" : t == UType.Int64 ? "int64" : "double") switch
        {
            ("Abs", "int") => "Abs_Int", ("Abs", "int64") => "Abs_Int64", ("Abs", _) => "Abs",
            ("Min", "int") => "Min", ("Max", "int") => "Max", ("Min", "int64") => "MinInt64", ("Max", "int64") => "MaxInt64",
            ("Min", _) => "FMin", ("Max", _) => "FMax",
            ("Clamp", "int") => "Clamp", ("Clamp", "int64") => "ClampInt64", ("Clamp", _) => "FClamp",
            ("Sqrt", _) => "Sqrt", ("Sin", _) => "Sin", ("Cos", _) => "Cos", ("Tan", _) => "Tan", ("Pow", _) => "MultiplyMultiply_FloatFloat",
            ("Floor", _) => "FFloor64", ("Ceiling", _) => "FCeil64", ("Round", _) => "Round64", ("Truncate", _) => "FTrunc64",
            ("Exp", _) => "Exp", ("Log", _) => "Loge", ("Atan2", _) => "Atan2",
            _ => null,
        };
        if (fnName == null) throw Error(inv, $"Math.{name} is not supported");
        var f = LibFn("UKismetMathLibrary", fnName);
        var ps = f.Inputs.ToList();
        var call = CallMath(f, args.Select((a, i) => Coerce(a, ps[i].Type, inv.Arguments[i].Value)).ToArray());
        var ret = f.Return!.Type;
        var want = sym.Map(inv.Type)!;
        return new RValue(Coerce(new RValue(call, ret), want, inv), want);
    }

    // ------------------------------------------------------------------- collections & strings

    KismetExpression ArrayCall(string name, Var list, LocalVar? result, KismetExpression[] rest) =>
        LibraryContextCall("UKismetArrayLibrary", name, list, result, rest);

    KismetExpression MapCall(string name, Var map, LocalVar? result, KismetExpression[] rest) =>
        LibraryContextCall("UBlueprintMapLibrary", name, map, result, rest);

    KismetExpression SetCall(string name, Var set, LocalVar? result, KismetExpression[] rest) =>
        LibraryContextCall("UBlueprintSetLibrary", name, set, result, rest);

    /// <summary>Wildcard container functions are called through the library's default object, like UE does.</summary>
    KismetExpression LibraryContextCall(string lib, string name, Var container, LocalVar? result, KismetExpression[] rest)
    {
        var f = LibFn(lib, name);
        var call = new EX_FinalFunction { StackNode = s.Ref(Import(f)), Parameters = new[] { container.Expr(s) }.Concat(rest).ToArray() };
        var ctx = s.Context(s.Object(pkg.ImportDefaultObject(f.OwnerPath)), call, result?.Pointer(s));
        return result != null ? s.Let(result.Type, result.Expr(s), ctx, result.Pointer(s)) : ctx;
    }

    void Effect(KismetExpression statement, LocalVar? _) => s.Emit(statement);

    Value CollectionValue(string fnName, Var container, UType type, IOperation at)
    {
        var result = Temp(type);
        var lib = fnName.StartsWith("Array") ? "UKismetArrayLibrary" : fnName.StartsWith("Map") ? "UBlueprintMapLibrary" : "UBlueprintSetLibrary";
        s.Emit(LibraryContextCall(lib, fnName, container, result, Array.Empty<KismetExpression>()));
        return result;
    }

    /// <summary>A list passed where C# takes an IEnumerable (AddRange): the implicit conversion is dropped, it must be a list.</summary>
    KismetExpression ListArg(IOperation value, UType listType)
    {
        while (value is IConversionOperation { IsImplicit: true } conversion) value = conversion.Operand;
        return RefSafe(Coerce(Lower(value), listType, value), listType);
    }

    bool CollectionMethod(IInvocationOperation inv, bool wantResult, out Value? result)
    {
        result = null;
        var def = inv.TargetMethod.ContainingType.OriginalDefinition;
        bool isList = SymbolEqualityComparer.Default.Equals(def, sym.List);
        bool isMap = SymbolEqualityComparer.Default.Equals(def, sym.Dictionary);
        bool isSet = SymbolEqualityComparer.Default.Equals(def, sym.HashSet);
        if (!isList && !isMap && !isSet) return false;
        var c = AsVar(Lower(inv.Instance!));
        KismetExpression arg(int i, UType t) => RefSafe(Coerce(Lower(inv.Arguments[i].Value), t, inv.Arguments[i].Value), t);
        var name = inv.TargetMethod.Name;
        LocalVar? ret = null;
        LocalVar R(UType t) => ret = Temp(t);
        if (isList)
        {
            var e = ((UType.Array)c.Type).Inner;
            s.Emit(name switch
            {
                "Add" => ArrayCall("Array_Add", c, null, new[] { arg(0, e) }),
                "AddRange" => ArrayCall("Array_Append", c, null, new[] { ListArg(inv.Arguments[0].Value, c.Type) }),
                "Clear" => ArrayCall("Array_Clear", c, null, Array.Empty<KismetExpression>()),
                "RemoveAt" => ArrayCall("Array_Remove", c, null, new[] { arg(0, UType.Int) }),
                "Remove" => ArrayCall("Array_RemoveItem", c, R(UType.Bool), new[] { arg(0, e) }),
                "Contains" => ArrayCall("Array_Contains", c, R(UType.Bool), new[] { arg(0, e) }),
                "IndexOf" => ArrayCall("Array_Find", c, R(UType.Int), new[] { arg(0, e) }),
                "Insert" => ArrayCall("Array_Insert", c, null, new[] { arg(1, e), arg(0, UType.Int) }),
                _ => throw Error(inv, $"List.{name} is not supported"),
            });
        }
        else if (isMap)
        {
            var mt = (UType.Map)c.Type;
            switch (name)
            {
                case "Add": s.Emit(MapCall("Map_Add", c, null, new[] { arg(0, mt.Key), arg(1, mt.Value) })); break;
                case "Remove": s.Emit(MapCall("Map_Remove", c, R(UType.Bool), new[] { arg(0, mt.Key) })); break;
                case "ContainsKey": s.Emit(MapCall("Map_Contains", c, R(UType.Bool), new[] { arg(0, mt.Key) })); break;
                case "Clear": s.Emit(MapCall("Map_Clear", c, null, Array.Empty<KismetExpression>())); break;
                case "TryGetValue":
                    s.Emit(MapCall("Map_Find", c, R(UType.Bool), new[] { arg(0, mt.Key), AsVarForOut(inv.Arguments[1].Value, mt.Value).Expr(s) }));
                    break;
                default: throw Error(inv, $"Dictionary.{name} is not supported");
            }
        }
        else
        {
            var e = ((UType.Set)c.Type).Element;
            // set.Add(x) used as a value: true when x wasn't in the set yet (Set_Add itself returns nothing).
            if (name == "Add" && wantResult)
            {
                var item = AsVar(new RValue(arg(0, e), e));
                var added = Temp(UType.Bool);
                s.Emit(SetCall("Set_Contains", c, added, new[] { item.Expr(s) }));
                Store(added, CallMath("UKismetMathLibrary", "Not_PreBool", added.Expr(s)));
                s.Emit(SetCall("Set_Add", c, null, new[] { item.Expr(s) }));
                result = added;
                return true;
            }
            s.Emit(name switch
            {
                "Add" => SetCall("Set_Add", c, null, new[] { arg(0, e) }),
                "Remove" => SetCall("Set_Remove", c, R(UType.Bool), new[] { arg(0, e) }),
                "Contains" => SetCall("Set_Contains", c, R(UType.Bool), new[] { arg(0, e) }),
                "Clear" => SetCall("Set_Clear", c, null, Array.Empty<KismetExpression>()),
                _ => throw Error(inv, $"HashSet.{name} is not supported"),
            });
            if (name == "Add" && wantResult) { result = new RValue(S.Bool(true), UType.Bool); return true; }
        }
        result = ret;
        return true;
    }

    Value? StringMethod(IInvocationOperation inv)
    {
        var m = inv.TargetMethod;
        if (m.ContainingType.SpecialType != SpecialType.System_String) return null;
        KismetExpression self() => Read(Lower(inv.Instance!));
        // Arguments in parameter order; a char constant (',') is a one-character string.
        var args = inv.Arguments.OrderBy(a => a.Parameter?.Ordinal ?? 0).Select(a => a.Value).ToList();
        KismetExpression arg(int i) => StrArg(args[i]);
        KismetExpression num(int i) => Coerce(Lower(args[i]), UType.Int, args[i]);
        KismetExpression str(string fnName, params KismetExpression[] a) => CallMath("UKismetStringLibrary", fnName, a);
        // Whether a StringComparison / StringSplitOptions argument is a constant with this flag.
        bool flag(int i, int bits) => i < args.Count && args[i].ConstantValue.Value is int v ? (v & bits) != 0
            : i < args.Count && args[i] is not IDefaultValueOperation && args[i].ConstantValue.Value is not null ? throw Error(args[i], "use a constant here") : false;
        bool ignoreCase(int i) => i < args.Count && args[i].ConstantValue.Value is int c && c is 1 or 3 or 5; // *IgnoreCase
        // ESearchCase::CaseSensitive = 0 / IgnoreCase = 1, ESearchDir::FromStart = 0
        switch (m.Name, args.Count)
        {
            case ("Split", _):
            {
                // ParseIntoArray(text, delimiter, cullEmpty): StringSplitOptions.RemoveEmptyEntries = 1, TrimEntries (2) isn't supported.
                if (flag(1, 2)) throw Error(inv, "StringSplitOptions.TrimEntries is not supported: Trim() each part");
                var list = Temp(new UType.Array(UType.String));
                Store(list, str("ParseIntoArray", self(), arg(0), S.Bool(flag(1, 1))));
                return list;
            }
            case ("Join", 2):
            {
                var values = Lower(StripConversions(args[1]));
                if (values.Type is not UType.Array { Inner: var inner } || inner != UType.String)
                    throw Error(inv, "string.Join takes a list of strings: convert first, e.g. items.Select(x => x.ToString())");
                return new RValue(str("JoinStringArray", RefSafe(Read(values), values.Type), arg(0)), UType.String);
            }
            case ("Format", >= 2) when inv.Instance == null:
                return StringFormat(inv, args);
            case ("PadLeft" or "PadRight", 1):
            {
                // LeftPad/RightPad pad to a total width, like PadLeft/PadRight (checked in game).
                return new RValue(str(m.Name == "PadLeft" ? "LeftPad" : "RightPad", self(), num(0)), UType.String);
            }
        }
        var expr = (m.Name, args.Count) switch
        {
            ("Contains", 1) => str("Contains", self(), arg(0), S.Bool(true), S.Bool(false)),
            ("Contains", 2) => str("Contains", self(), arg(0), S.Bool(!ignoreCase(1)), S.Bool(false)),
            ("StartsWith", 1) => str("StartsWith", self(), arg(0), S.Byte(0)),
            ("StartsWith", 2) => str("StartsWith", self(), arg(0), S.Byte(ignoreCase(1) ? (byte)1 : (byte)0)),
            ("EndsWith", 1) => str("EndsWith", self(), arg(0), S.Byte(0)),
            ("EndsWith", 2) => str("EndsWith", self(), arg(0), S.Byte(ignoreCase(1) ? (byte)1 : (byte)0)),
            ("ToUpper", 0) or ("ToUpperInvariant", 0) => str("ToUpper", self()),
            ("ToLower", 0) or ("ToLowerInvariant", 0) => str("ToLower", self()),
            ("Trim", 0) => str("TrimTrailing", str("Trim", self())),
            ("TrimStart", 0) => str("Trim", self()),
            ("TrimEnd", 0) => str("TrimTrailing", self()),
            ("Substring", 1) => str("RightChop", self(), arg(0)),
            ("Substring", 2) => str("Mid", self(), arg(0), arg(1)),
            ("IndexOf", 1) => str("FindSubstring", self(), arg(0), S.Bool(true), S.Bool(false), S.Int(-1)),
            ("IndexOf", 2) when args[1].Type?.SpecialType != SpecialType.System_Int32 => str("FindSubstring", self(), arg(0), S.Bool(!ignoreCase(1)), S.Bool(false), S.Int(-1)),
            ("IndexOf", 2) => str("FindSubstring", self(), arg(0), S.Bool(true), S.Bool(false), num(1)),
            ("LastIndexOf", 1) => str("FindSubstring", self(), arg(0), S.Bool(true), S.Bool(true), S.Int(-1)),
            ("Replace", 2) => str("Replace", self(), arg(0), arg(1), S.Byte(0)),
            ("Replace", 3) when args[2].Type?.SpecialType != SpecialType.System_Boolean => str("Replace", self(), arg(0), arg(1), S.Byte(ignoreCase(2) ? (byte)1 : (byte)0)),
            ("Equals", 1) when inv.Instance != null => str("EqualEqual_StrStr", self(), arg(0)),
            ("Equals", 2) when inv.Instance != null => str(ignoreCase(1) ? "EqualEqual_StriStri" : "EqualEqual_StrStr", self(), arg(0)),
            ("Equals", 2) => str("EqualEqual_StrStr", arg(0), arg(1)),
            ("Equals", 3) => str(ignoreCase(2) ? "EqualEqual_StriStri" : "EqualEqual_StrStr", arg(0), arg(1)),
            ("IsNullOrEmpty", 1) => str("IsEmpty", arg(0)),
            ("IsNullOrWhiteSpace", 1) => str("IsEmpty", str("Trim", arg(0))),
            ("Concat", 2) => str("Concat_StrStr", arg(0), arg(1)),
            ("Concat", 3) => str("Concat_StrStr", str("Concat_StrStr", arg(0), arg(1)), arg(2)),
            ("ToString", 0) => self(),
            _ => throw Error(inv, $"string.{m.Name} is not supported with these arguments"),
        };
        var type = sym.Map(m.ReturnType) ?? UType.String;
        return new RValue(expr, type);
    }

    /// <summary>
    /// string.Format("{0} of {1:0.0}", a, b) with a constant format: the parts are concatenated like an interpolated
    /// string ({{ and }} are braces, alignment isn't supported).
    /// </summary>
    Value StringFormat(IInvocationOperation inv, List<IOperation> args)
    {
        if (args[0].ConstantValue.Value is not string format) throw Error(args[0], "string.Format needs a constant format string (or use $\"...\")");
        var values = args.Skip(1).Select(StripConversions).ToList();
        // string.Format(f, params object[]): the array of boxed values.
        if (values is [IArrayCreationOperation { Initializer: { } init }]) values = init.ElementValues.Select(StripConversions).ToList();
        KismetExpression? result = null;
        void Append(KismetExpression part) => result = result == null ? part : CallMath("UKismetStringLibrary", "Concat_StrStr", result, part);
        var text = new System.Text.StringBuilder();
        for (int i = 0; i < format.Length; i++)
        {
            char c = format[i];
            if ((c == '{' || c == '}') && i + 1 < format.Length && format[i + 1] == c) { text.Append(c); i++; continue; }
            if (c == '}') throw Error(args[0], "unmatched } in the format (write }} for a brace)");
            if (c != '{') { text.Append(c); continue; }
            int close = format.IndexOf('}', i);
            if (close < 0) throw Error(args[0], "unmatched { in the format (write {{ for a brace)");
            var hole = format[(i + 1)..close];
            var colon = hole.IndexOf(':');
            var indexText = colon < 0 ? hole : hole[..colon];
            if (indexText.Contains(',')) throw Error(args[0], "alignment in format strings ({0,10}) is not supported");
            if (!int.TryParse(indexText.Trim(), out var index) || index < 0 || index >= values.Count)
                throw Error(args[0], $"format item {{{hole}}} has no matching argument");
            if (text.Length > 0) { Append(S.Str(text.ToString())); text.Clear(); }
            Append(FormatValue(Lower(values[index]), colon < 0 ? null : hole[(colon + 1)..], values[index]));
            i = close;
        }
        if (text.Length > 0 || result == null) Append(S.Str(text.ToString()));
        return new RValue(result!, UType.String);
    }

    /// <summary>A string argument; a char constant (',') or a params char[] of one constant becomes a one-character string.</summary>
    KismetExpression StrArg(IOperation a)
    {
        a = StripConversions(a);
        if (a is IArrayCreationOperation { Initializer.ElementValues: [var single] }) a = StripConversions(single);
        if (a.ConstantValue.Value is char c) return S.Str(c.ToString());
        if (a.Type?.SpecialType == SpecialType.System_Char) throw Error(a, "char values are not supported: use a string (\"x\")");
        return Read(Lower(a));
    }

    static IOperation StripConversions(IOperation op)
    {
        while (op is IConversionOperation { IsImplicit: true } c) op = c.Operand;
        return op;
    }

    /// <summary>int.Parse, double.TryParse... (Unreal reads the leading number; text that isn't a number gives 0).</summary>
    Value? ParseMethod(IInvocationOperation inv)
    {
        var m = inv.TargetMethod;
        if (m.Name is not ("Parse" or "TryParse") || inv.Arguments.Length is 0) return null;
        string? conv = m.ContainingType.SpecialType switch
        {
            SpecialType.System_Int32 => "Conv_StringToInt", SpecialType.System_Int64 => "Conv_StringToInt64",
            SpecialType.System_Double or SpecialType.System_Single => "Conv_StringToDouble", _ => null,
        };
        if (conv == null) return null;
        var type = sym.Map(m.ContainingType)!;
        var text = AsVar(new RValue(StrArg(inv.Arguments[0].Value), UType.String));
        var value = new RValue(CallMath("UKismetStringLibrary", conv, text.Expr(s)), conv == "Conv_StringToDouble" ? UType.Double : type);
        if (m.Name == "Parse") return new RValue(Coerce(value, type, inv), type);
        // TryParse(text, out n): IsNumeric decides; n is 0 when it isn't a number.
        var outVar = AsVarForOut(inv.Arguments.First(a => a.Parameter?.RefKind == RefKind.Out).Value, type);
        var ok = Temp(UType.Bool);
        Store(ok, CallMath("UKismetStringLibrary", "IsNumeric", text.Expr(s)));
        Store(outVar, Read(Default(type, inv)));
        var end = s.NewLabel("parse");
        s.JumpIfNot(ok.Expr(s), end);
        Store(outVar, Coerce(value, type, inv));
        s.Mark(end);
        return ok;
    }

    /// <summary>
    /// {value} or {value:format}. Numeric formats "0", "0.0", "0.##"..., "F2" and "N1" are formatted
    /// with Unreal's text formatting (rounding half away from zero); other formats are errors.
    /// </summary>
    KismetExpression Interpolation(IInterpolationOperation i)
    {
        if (i.Alignment != null) throw Error(i, "alignment in interpolated strings ({x,10}) is not supported");
        // C# exposes the format as a string literal (or, in some shapes, a text part wrapping one).
        var format = i.FormatString?.ConstantValue.Value as string
            ?? (i.FormatString as IInterpolatedStringTextOperation)?.Text.ConstantValue.Value as string;
        return FormatValue(Lower(i.Expression), format, i);
    }

    /// <summary>A value as text, with an optional number format (shared by interpolation and string.Format).</summary>
    KismetExpression FormatValue(Value value, string? format, IOperation i)
    {
        if (format == null) return ToStringExpr(value, i);
        int minFrac, maxFrac;
        bool grouping = false;
        var m = System.Text.RegularExpressions.Regex.Match(format, @"^0(\.(0*)(#*))?$");
        var fn = System.Text.RegularExpressions.Regex.Match(format, @"^([FfNn])(\d?)$");
        if (m.Success)
        {
            minFrac = m.Groups[2].Value.Length;
            maxFrac = minFrac + m.Groups[3].Value.Length;
        }
        else if (fn.Success)
        {
            minFrac = maxFrac = fn.Groups[2].Value.Length > 0 ? int.Parse(fn.Groups[2].Value) : 2;
            grouping = fn.Groups[1].Value is "N" or "n";
        }
        else throw Error(i, $"format \"{format}\" is not supported; use 0, 0.0, 0.00, 0.##, F2 or N1");
        if (value.Type is not UType.Prim { Kind: "IntProperty" or "Int64Property" or "FloatProperty" or "DoubleProperty" or "ByteProperty" })
            throw Error(i, $"number formats need a number, not {value.Type}");
        // ERoundingMode::HalfFromZero = 1
        var text = CallMath("UKismetTextLibrary", "Conv_DoubleToText", Coerce(value, UType.Double, i), S.Byte(1), S.Bool(false),
            S.Bool(grouping), S.Int(1), S.Int(324), S.Int(minFrac), S.Int(maxFrac));
        return CallMath("UKismetTextLibrary", "Conv_TextToString", text);
    }

    KismetExpression ToStringExpr(Value v, IOperation at)
    {
        var x = Read(v);
        return v.Type switch
        {
            UType.Prim { Kind: "StrProperty" } => x,
            UType.Prim { Kind: "IntProperty" } => CallMath("UKismetStringLibrary", "Conv_IntToString", x),
            UType.Prim { Kind: "Int64Property" } => CallMath("UKismetStringLibrary", "Conv_Int64ToString", x),
            UType.Prim { Kind: "DoubleProperty" } => CallMath("UKismetStringLibrary", "Conv_DoubleToString", x),
            UType.Prim { Kind: "FloatProperty" } => CallMath("UKismetStringLibrary", "Conv_DoubleToString", CallMath("UKismetMathLibrary", "Conv_FloatToDouble", x)),
            UType.Prim { Kind: "BoolProperty" } => CallMath("UKismetStringLibrary", "Conv_BoolToString", x),
            UType.Prim { Kind: "ByteProperty" } or UType.Enum => CallMath("UKismetStringLibrary", "Conv_ByteToString", x),
            UType.Prim { Kind: "NameProperty" } => CallMath("UKismetStringLibrary", "Conv_NameToString", x),
            UType.Prim { Kind: "TextProperty" } => CallMath("UKismetTextLibrary", "Conv_TextToString", x),
            UType.Object or UType.Class => CallMath("UKismetStringLibrary", "Conv_ObjectToString", x),
            UType.Struct { StructPath: "/Script/CoreUObject.Vector" } => CallMath("UKismetStringLibrary", "Conv_VectorToString", x),
            UType.Struct { StructPath: "/Script/CoreUObject.Rotator" } => CallMath("UKismetStringLibrary", "Conv_RotatorToString", x),
            _ => throw Error(at, $"cannot convert {v.Type} to string"),
        };
    }

    // ------------------------------------------------------------------- intrinsics

    Value? Intrinsic(string id, IOperation op, IOperation? instance, IReadOnlyList<IOperation> args, bool wantResult = true)
    {
        Value arg(int i) => Lower(args[i]);
        var method = (op as IInvocationOperation)?.TargetMethod;
        switch (id)
        {
            case "name.from-string":
                return args[0].ConstantValue.Value is string lit ? new RValue(s.NameConst(lit), UType.Name)
                    : new RValue(CallMath("UKismetStringLibrary", "Conv_StringToName", Read(arg(0))), UType.Name);
            case "name.to-string": return new RValue(CallMath("UKismetStringLibrary", "Conv_NameToString", Read(Lower(instance!))), UType.String);
            case "name.equals": return new RValue(CallMath("UKismetMathLibrary", "EqualEqual_NameName", Read(arg(0)), Read(arg(1))), UType.Bool);
            case "name.not-equals": return new RValue(CallMath("UKismetMathLibrary", "NotEqual_NameName", Read(arg(0)), Read(arg(1))), UType.Bool);
            case "name.none": return new RValue(s.NameConst("None"), UType.Name);
            case "text.from-string": return new RValue(CallMath("UKismetTextLibrary", "Conv_StringToText", Read(arg(0))), UType.Text);
            case "text.to-string": return new RValue(CallMath("UKismetTextLibrary", "Conv_TextToString", Read(Lower(instance!))), UType.String);
            case "mod-name": return new RValue(S.Str(cls.Mod.ModName), UType.String);
            case "subclass.null": return new RValue(S.NoObject(), sym.Map(op.Type)!);
            case "class-of":
            {
                var t = method!.TypeArguments[0];
                return new RValue(s.Object(ClassImport(t, op)), new UType.Class(sym.ClassPath(t)!));
            }
            case "object-at":
            {
                var path = args[0].ConstantValue.Value as string ?? throw Error(op, "Unreal.ObjectAt needs a constant path");
                var t = method!.TypeArguments[0];
                return new RValue(s.Object(pkg.ImportObject(path, sym.ClassPath(t)!)), new UType.Object(sym.ClassPath(t)!));
            }
            case "class-at":
            {
                var path = args[0].ConstantValue.Value as string ?? throw Error(op, "Unreal.ClassAt needs a constant path");
                var t = method!.TypeArguments[0];
                return new RValue(s.Object(pkg.ImportClass(path)), new UType.Class(sym.ClassPath(t)!));
            }
            case "load-class":
            {
                // Loaded at run time (not imported like ClassAt), so a missing class is null instead of a load failure.
                var classPath = sym.ClassPath(method!.TypeArguments[0]) ?? throw Error(op, "Unreal.LoadClass needs a class type");
                var classType = new UType.Class(classPath);
                var softPath = new UType.Struct("/Script/CoreUObject.SoftClassPath", 32);
                var path = RefSafe(CallMath("UKismetSystemLibrary", "MakeSoftClassPath", Coerce(arg(0), UType.String, args[0])), softPath);
                var result = Temp(classType);
                Store(result, CallMath("UKismetSystemLibrary", "LoadClassAsset_Blocking", CallMath("UKismetSystemLibrary", "Conv_SoftClassPathToSoftClassRef", path)));
                // Not a T (or missing): null.
                var wrongType = s.NewLabel("loadclass_null"); var end = s.NewLabel("loadclass_end");
                s.JumpIfNot(CallMath("UKismetMathLibrary", "ClassIsChildOf", result.Expr(s), s.Object(pkg.ImportClass(classPath))), wrongType);
                s.Jump(end);
                s.Mark(wrongType);
                Store(result, S.NoObject());
                s.Mark(end);
                return result;
            }
            case "datatable-row":
            {
                var rowType = sym.Map(method!.TypeArguments[0]) ?? throw Error(op, "DataTableRow needs a game struct type");
                var table = Read(Lower(StripObject(args[0])));
                var rowName = Coerce(arg(1), UType.Name, args[1]);
                var outRow = AsVarForOut(args[2], rowType);
                var f = LibFn("UDataTableFunctionLibrary", "GetDataTableRowFromName");
                var found = Temp(UType.Bool);
                var call = new EX_FinalFunction { StackNode = s.Ref(Import(f)), Parameters = new[] { table, rowName, outRow.Expr(s) } };
                Store(found, s.Context(s.Object(pkg.ImportDefaultObject(f.OwnerPath)), call, found.Pointer(s)));
                return found;
            }
            case "co-start" or "co-stop" or "co-running":
            {
                var (routine, call) = CoroutineCall(args[0]);
                var state = CoroutineState(routine);
                if (id == "co-running") return Compare(BinaryOperatorKind.NotEquals, state, Constant(0, null, op, UType.Int), op);
                CallSdk("Coroutine", "Cancel", op, S.Self(), S.Str(routine.Name));
                if (id == "co-stop") { Store(state, S.Int(0)); return null; }
                // The arguments go into the coroutine's variables, then its first step runs right away.
                var values = routine.CoroutineParams.Select(p => Coerce(Lower(call.Arguments.First(a => SymbolEqualityComparer.Default.Equals(a.Parameter, p.Param)).Value), p.Type, call)).ToList();
                for (int i = 0; i < values.Count; i++)
                    Store(new LocalVar(routine.CoroutineParams[i].Name, routine.CoroutineParams[i].Type, fn.Index, Member: cls.Blueprint.ClassIndex), values[i]);
                Store(state, S.Int(1));
                s.Emit(new EX_LocalFinalFunction { StackNode = routine.Index!, Parameters = Array.Empty<KismetExpression>() });
                return null;
            }
            case "save-load" or "save-write":
            {
                // ModSave.Load/Save<T>: the generated NeoRuneSaves.Saves.Load_<T> / Save_<T> (see ModCompiler.SaveClasses).
                var t = method!.TypeArguments[0];
                var fnName = (id == "save-load" ? "Load_" : "Save_") + ModCompiler.SaveName(t);
                var target = cls.Mod.Compilation.GetTypeByMetadataName("NeoRuneSaves.Saves")?.GetMembers(fnName).OfType<IMethodSymbol>().FirstOrDefault()
                    ?? throw Error(op, $"no save functions for {t}");
                var plan = cls.Callable(target, op);
                var callArgs = new List<KismetExpression> { Coerce(Lower(args[0]), UType.String, args[0]) };
                var (_, _, dataType, dataOut) = plan.Params[1];
                callArgs.Add(dataOut ? AsVarForOut(args[1], dataType).Expr(s) : Coerce(Lower(args[1]), dataType, args[1]));
                return CallSource(target, plan, null, callArgs, wantResult);
            }
            case { } raise when raise.StartsWith("raise:"):
            {
                // raise:<Event>(target, args...): calls every handler bound to that event of a game object.
                var eventName = raise["raise:".Length..];
                var targetType = args[0].Type as INamedTypeSymbol ?? throw Error(op, "raise needs an object");
                IEventSymbol? ev = null;
                for (var t = targetType; t != null && ev == null; t = t.BaseType) ev = t.GetMembers(eventName).OfType<IEventSymbol>().FirstOrDefault();
                if (ev == null || sym.Property(ev) is not { } bound || bound.Type is not UType.MulticastDelegate md) throw Error(op, $"{targetType.Name} has no event {eventName}");
                var target = AsVar(Lower(args[0]));
                var delegateVar = new ObjectMember(Read(target), bound.Name, bound.Type, pkg.ImportClass(bound.Owner));
                var ps = ((INamedTypeSymbol)ev.Type).DelegateInvokeMethod!.Parameters;
                var callArgs = new KismetExpression[ps.Length];
                for (int i = 0; i < ps.Length; i++)
                {
                    var type = sym.Map(ps[i].Type) ?? throw Error(op, $"parameter type '{ps[i].Type}' has no Unreal equivalent");
                    callArgs[i] = RefSafe(Coerce(Lower(args[i + 1]), type, args[i + 1]), type);
                }
                s.Emit(new EX_CallMulticastDelegate { StackNode = s.Ref(pkg.ImportFunction(md.SignaturePath, true)), Delegate = delegateVar.Expr(s), Parameters = callArgs });
                return null;
            }
            case "class-object":
                return new RValue(Read(Lower(args[0])), new UType.Object("/Script/CoreUObject.Class"));
            case "co-wait":
                throw Error(op, "Coroutine.Wait only works as yield return Coroutine.Wait(seconds) in a coroutine");
            case "struct-of":
            {
                var structType = sym.Map(method!.TypeArguments[0]) as UType.Struct ?? throw Error(op, "StructOf needs a game struct type");
                return new RValue(s.Object(pkg.ImportStruct(structType.StructPath)), new UType.Object("/Script/CoreUObject.ScriptStruct"));
            }
            case "message-payload":
            {
                // GetPayload is a wildcard (custom thunk) function: it reads the out parameter's struct type itself.
                var payloadType = sym.Map(method!.TypeArguments[0]) as UType.Struct ?? throw Error(op, "the payload must be a game struct type");
                var message = Read(Lower(StripObject(args[0])));
                var outPayload = AsVarForOut(args[1], payloadType);
                var listener = cls.Mod.Compilation.GetTypeByMetadataName("UE.GameplayMessageRuntime.UAsyncAction_ListenForGameplayMessage")
                    ?.GetMembers("GetPayload").OfType<IMethodSymbol>().FirstOrDefault();
                var f = (listener != null ? sym.Function(listener) : null) ?? throw Error(op, "GetPayload is missing from the game API");
                var found = Temp(UType.Bool);
                var call = new EX_FinalFunction { StackNode = s.Ref(Import(f)), Parameters = new[] { outPayload.Expr(s) } };
                Store(found, s.Context(message, call, found.Pointer(s)));
                return found;
            }
            case "weak.get":
            {
                var w = AsVar(Lower(instance!));
                return new RValue(Read(w), new UType.Object(((UType.WeakObject)w.Type).ClassPath));
            }
            case "weak.from": return new RValue(Read(arg(0)), sym.Map(op.Type)!);
        }
        throw Error(op, $"intrinsic '{id}' is not implemented");
    }

    // ------------------------------------------------------------------- delegates

    void EventAssign(IEventAssignmentOperation ev)
    {
        if (ev.EventReference is not IEventReferenceOperation er) throw Error(ev, "unsupported event");
        var target = EventVar(er);
        var handler = DelegateValue(ev.HandlerValue as IDelegateCreationOperation
            ?? (ev.HandlerValue as IConversionOperation)?.Operand as IDelegateCreationOperation
            ?? throw Error(ev, "event handlers must be methods of the mod class"));
        s.Emit(ev.Adds
            ? new EX_AddMulticastDelegate { Delegate = target.Expr(s), DelegateToAdd = Read(handler) }
            : new EX_RemoveMulticastDelegate { Delegate = target.Expr(s), DelegateToAdd = Read(handler) });
    }

    /// <summary>The multicast delegate variable behind an event: a game event (UProperty) or an event declared in a mod class.</summary>
    Var EventVar(IEventReferenceOperation er)
    {
        bool self = er.Instance is null or IInstanceReferenceOperation;
        if (sym.Property(er.Event) is { } bound)
        {
            var owner = pkg.ImportClass(bound.Owner);
            return self ? new SelfMember(bound.Name, bound.Type, owner) : new ObjectMember(Read(Lower(er.Instance!)), bound.Name, bound.Type, owner);
        }
        var own = cls.Field(er.Event) ?? throw Error(er, $"event '{er.Event.Name}' is not an Unreal delegate");
        return self ? own : new ObjectMember(Read(Lower(er.Instance!)), own.Name, own.Type, cls.ImportOwnerOf(er.Event));
    }

    /// <summary>Raising an event of a mod class (Fired(), Fired.Invoke(), Fired?.Invoke()): calls every bound handler.</summary>
    Value? RaiseEvent(IInvocationOperation inv)
    {
        var target = AsVar(Lower(inv.Instance!));
        if (target.Type is not UType.MulticastDelegate md) throw Error(inv, "only events can be invoked (single delegates can't be called from a mod)");
        var ps = inv.TargetMethod.Parameters;
        var args = new KismetExpression[ps.Length];
        for (int i = 0; i < ps.Length; i++)
        {
            var type = sym.Map(ps[i].Type) ?? throw Error(inv, $"parameter type '{ps[i].Type}' has no Unreal equivalent");
            var value = inv.Arguments.First(a => a.Parameter?.Ordinal == i).Value;
            args[i] = RefSafe(Coerce(Lower(value), type, value), type);
        }
        s.Emit(new EX_CallMulticastDelegate { StackNode = s.Ref(pkg.ImportFunction(md.SignaturePath, true)), Delegate = target.Expr(s), Parameters = args });
        return null;
    }

    Value DelegateValue(IDelegateCreationOperation dc)
    {
        // A lambda becomes a function of the class (Unreal delegates bind functions by name).
        if (dc.Target is IAnonymousFunctionOperation lambda)
        {
            CheckNoCaptures(lambda.Symbol, lambda.Body);
            var fn = cls.Callable(lambda.Symbol, dc);
            return new RValue(new EX_InstanceDelegate { FunctionName = pkg.Name(fn.Name) }, sym.Map(dc.Type) ?? new UType.Delegate("?"));
        }
        if (dc.Target is not IMethodReferenceOperation mr) throw Error(dc, "delegates must reference a method or a lambda");
        if (mr.Instance is not (null or IInstanceReferenceOperation)) throw Error(dc, "delegates can only bind methods of the mod class itself");
        var target = cls.Callable(mr.Method, dc);
        return new RValue(new EX_InstanceDelegate { FunctionName = pkg.Name(target.Name) }, sym.Map(dc.Type) ?? new UType.Delegate("?"));
    }

    /// <summary>
    /// Lambdas and local functions become functions of the class, so they can use fields and their own parameters and
    /// locals, but not the enclosing method's locals or parameters (Blueprint functions have no closures).
    /// </summary>
    static void CheckNoCaptures(IMethodSymbol fn, IOperation body)
    {
        foreach (var op in body.DescendantsAndSelf())
        {
            ISymbol? used = op switch
            {
                ILocalReferenceOperation l => l.Local,
                IParameterReferenceOperation p => p.Parameter,
                _ => null,
            };
            if (used == null) continue;
            // Declared inside the lambda / local function (or a lambda nested in it): fine.
            for (var owner = used.ContainingSymbol; owner != null; owner = owner.ContainingSymbol)
                if (SymbolEqualityComparer.Default.Equals(owner, fn)) goto next;
            throw new CompileError($"'{used.Name}' belongs to the enclosing method: lambdas and local functions can't capture its locals or parameters (Blueprint functions have no closures). Store it in a field instead.", op.Syntax.GetLocation());
            next:;
        }
    }

    // ------------------------------------------------------------------- operators

    Value BinaryOp(IBinaryOperation b)
    {
        if (b.OperatorMethod != null && Symbols.IntrinsicId(b.OperatorMethod) is { } id)
            return Intrinsic(id, b, null, new[] { b.LeftOperand, b.RightOperand })!;
        switch (b.OperatorKind)
        {
            case BinaryOperatorKind.ConditionalAnd:
            case BinaryOperatorKind.ConditionalOr:
            {
                bool and = b.OperatorKind == BinaryOperatorKind.ConditionalAnd;
                var result = Temp(UType.Bool);
                Store(result, Bool(b.LeftOperand));
                var end = s.NewLabel(and ? "and" : "or");
                // and: skip right side when left is false; or: skip when left is true
                s.JumpIfNot(and ? result.Expr(s) : CallMath("UKismetMathLibrary", "Not_PreBool", result.Expr(s)), end);
                Store(result, Bool(b.RightOperand));
                s.Mark(end);
                return result;
            }
        }
        if (b.OperatorKind is BinaryOperatorKind.Equals or BinaryOperatorKind.NotEquals
            && (IsNullLiteral(b.LeftOperand) || IsNullLiteral(b.RightOperand)))
        {
            var operand = IsNullLiteral(b.LeftOperand) ? b.RightOperand : b.LeftOperand;
            var isNull = IsNull(Lower(StripObject(operand)), b);
            return b.OperatorKind == BinaryOperatorKind.Equals ? isNull
                : new RValue(CallMath("UKismetMathLibrary", "Not_PreBool", Read(isNull)), UType.Bool);
        }
        var left = Lower(StripObject(b.LeftOperand));
        var right = Lower(StripObject(b.RightOperand));
        if (b.Type?.SpecialType == SpecialType.System_String && b.OperatorKind == BinaryOperatorKind.Add)
            return new RValue(CallMath("UKismetStringLibrary", "Concat_StrStr", ToStringExpr(left, b.LeftOperand), ToStringExpr(right, b.RightOperand)), UType.String);
        if (b.OperatorKind is BinaryOperatorKind.Equals or BinaryOperatorKind.NotEquals or BinaryOperatorKind.LessThan
            or BinaryOperatorKind.LessThanOrEqual or BinaryOperatorKind.GreaterThan or BinaryOperatorKind.GreaterThanOrEqual)
            return Compare(b.OperatorKind, left, right, b);
        var type = sym.Map(b.Type) ?? throw Error(b, $"unsupported operand type {b.Type}");
        return Binary(b.OperatorKind, left, right, type, b);
    }

    
    static bool IsNullLiteral(IOperation op) => op.ConstantValue is { HasValue: true, Value: null };

    /// <summary>
    /// "value is null" as a bool. Only object and class references can be null in Unreal: collections, strings,
    /// structs and the like are values, so for them this is false (the value is still evaluated). Never pass
    /// those to EqualEqual_ObjectObject: the VM copies e.g. a TArray into the native's 8-byte UObject* slot as if
    /// it were an array, destroying garbage elements, and the game crashes.
    /// </summary>
    Value IsNull(Value value, IOperation at)
    {
        switch (value.Type)
        {
            case UType.Object or UType.Class or UType.Interface:
                return new RValue(CallMath("UKismetMathLibrary", "EqualEqual_ObjectObject", Read(value), S.NoObject()), UType.Bool);
            case UType.SoftObject:
                return new RValue(CallMath("UKismetMathLibrary", "Not_PreBool", CallMath("UKismetSystemLibrary", "IsValidSoftObjectReference", Read(value))), UType.Bool);
            case UType.SoftClass:
                return new RValue(CallMath("UKismetMathLibrary", "Not_PreBool", CallMath("UKismetSystemLibrary", "IsValidSoftClassReference", Read(value))), UType.Bool);
            case UType.WeakObject:
                throw Error(at, "check a weak reference with .Get() == null");
        }
        // Keep the operand's side effects (e.g. a call), then the constant.
        if (value is not Var) Store(Temp(value.Type), Read(value));
        return new RValue(S.Bool(false), UType.Bool);
    }

    /// <summary>string + x and reference comparisons convert operands to object; the real type is what matters here.</summary>
    static IOperation StripObject(IOperation op)
    {
        while (op is IConversionOperation { Type.SpecialType: SpecialType.System_Object } c) op = c.Operand;
        return op;
    }

    Value Compare(BinaryOperatorKind kind, Value left, Value right, IOperation at)
    {
        var prefix = kind switch
        {
            BinaryOperatorKind.Equals => "EqualEqual", BinaryOperatorKind.NotEquals => "NotEqual",
            BinaryOperatorKind.LessThan => "Less", BinaryOperatorKind.LessThanOrEqual => "LessEqual",
            BinaryOperatorKind.GreaterThan => "Greater", _ => "GreaterEqual",
        };
        var t = left.Type is UType.Object or UType.Class ? left.Type : right.Type is UType.Object or UType.Class ? right.Type : Wider(left.Type, right.Type);
        string lib = "UKismetMathLibrary", suffix;
        switch (t)
        {
            case UType.Object or UType.Interface: suffix = "ObjectObject"; break;
            case UType.Class: suffix = "ClassClass"; break;
            case UType.Enum: suffix = "ByteByte"; break;
            case UType.Prim p:
                suffix = p.Kind switch
                {
                    "IntProperty" => "IntInt", "Int64Property" => "Int64Int64", "ByteProperty" => "ByteByte",
                    "DoubleProperty" or "FloatProperty" => "DoubleDouble", "BoolProperty" => "BoolBool", "NameProperty" => "NameName",
                    "StrProperty" => "StrStr",
                    // No unsigned 64-bit math in UE; equality is the same bit pattern as int64.
                    "UInt64Property" when kind is BinaryOperatorKind.Equals or BinaryOperatorKind.NotEquals => "Int64Int64",
                    _ => throw Error(at, $"cannot compare {t} with {prefix}"),
                };
                if (p.Kind == "StrProperty") lib = "UKismetStringLibrary";
                // The game has string equality but no string ordering (no Less_StrStr/Greater_StrStr), so no <, > or OrderBy on strings.
                if (p.Kind == "StrProperty" && kind is not (BinaryOperatorKind.Equals or BinaryOperatorKind.NotEquals))
                    throw Error(at, "strings can't be compared by order (<, >, OrderBy on strings): the game has no function for it. Compare their lengths or a number you keep with them");
                if (p.Kind == "FloatProperty") t = UType.Double;
                break;
            default: throw Error(at, $"cannot compare values of type {t}");
        }
        var fnc = LibFn(lib, $"{prefix}_{suffix}");
        var ps = fnc.Inputs.ToList();
        return new RValue(CallMath(fnc, Coerce(left, ps[0].Type, at), Coerce(right, ps[1].Type, at)), UType.Bool);
    }

    static UType Wider(UType a, UType b)
    {
        int rank(UType t) => t == UType.Double ? 5 : t == UType.Float ? 4 : t == UType.Int64 ? 3 : t == UType.Int ? 2 : t == UType.Byte ? 1 : 0;
        return rank(a) >= rank(b) ? a : b;
    }

    Value Binary(BinaryOperatorKind kind, Value left, Value right, UType type, IOperation at)
    {
        if (type == UType.Bool)
        {
            var bfn = kind switch { BinaryOperatorKind.And => "BooleanAND", BinaryOperatorKind.Or => "BooleanOR", BinaryOperatorKind.ExclusiveOr => "BooleanXOR", _ => throw Error(at, $"operator {kind} on bool") };
            return new RValue(CallMath("UKismetMathLibrary", bfn, Read(left), Read(right)), UType.Bool);
        }
        if (type == UType.String && kind == BinaryOperatorKind.Add)
            return new RValue(CallMath("UKismetStringLibrary", "Concat_StrStr", ToStringExpr(left, at), ToStringExpr(right, at)), UType.String);
        if (kind is BinaryOperatorKind.LeftShift or BinaryOperatorKind.RightShift) return Shift(kind == BinaryOperatorKind.LeftShift, left, right, type, at);
        if (kind == BinaryOperatorKind.UnsignedRightShift) throw Error(at, ">>> is not supported: use >> (on a non-negative value it gives the same result)");
        var opType = type == UType.Float ? UType.Double : type;
        var suffix = opType == UType.Int ? "IntInt" : opType == UType.Int64 ? "Int64Int64" : opType == UType.Double ? "DoubleDouble" : opType == UType.Byte ? "ByteByte"
            : throw Error(at, $"arithmetic on {type} is not supported");
        var name = kind switch
        {
            BinaryOperatorKind.Add => "Add", BinaryOperatorKind.Subtract => "Subtract", BinaryOperatorKind.Multiply => "Multiply",
            BinaryOperatorKind.Divide => "Divide", BinaryOperatorKind.Remainder => "Percent",
            BinaryOperatorKind.And => "And", BinaryOperatorKind.Or => "Or", BinaryOperatorKind.ExclusiveOr => "Xor",
            _ => throw Error(at, $"operator {kind} is not supported"),
        };
        if (name == "Percent" && suffix == "DoubleDouble") suffix = "FloatFloat";
        var f = LibFn("UKismetMathLibrary", $"{name}_{suffix}");
        var ps = f.Inputs.ToList();
        var result = new RValue(CallMath(f, Coerce(left, ps[0].Type, at), Coerce(right, ps[1].Type, at)), f.Return!.Type);
        return type == UType.Float ? new RValue(Coerce(result, UType.Float, at), UType.Float) : result;
    }

    /// <summary>
    /// Unreal's math library has no shifts. x &lt;&lt; n is x * 2^n (the multiplication wraps exactly like a shift), and
    /// x &gt;&gt; n is (x &amp; ~(2^n - 1)) / 2^n: clearing the low bits first makes the division exact, so negative values
    /// round down like C#. A count only known at run time shifts one bit per loop step. Counts are masked like C# (&amp; 31, &amp; 63).
    /// </summary>
    Value Shift(bool left, Value value, Value count, UType type, IOperation at)
    {
        bool wide = type == UType.Int64;
        if (type != UType.Int && !wide) throw Error(at, $"shifts on {type} are not supported (use int or long)");
        int bits = wide ? 64 : 32;
        Value K(long v) => wide ? Constant(v, null, at, type) : Constant(unchecked((int)v), null, at, type);
        Value Op(BinaryOperatorKind k, Value a, Value b) => Binary(k, a, b, type, at);

        if (Read(count) is EX_IntConst c)
        {
            int n = c.Value & (bits - 1);
            if (n == 0) return value;
            if (left) return Op(BinaryOperatorKind.Multiply, value, K(1L << n));
            var cleared = Op(BinaryOperatorKind.And, value, K(~((1L << n) - 1)));
            // 2^(bits-1) doesn't fit the type: divide in two steps.
            return n < bits - 1 ? Op(BinaryOperatorKind.Divide, cleared, K(1L << n))
                : Op(BinaryOperatorKind.Divide, Op(BinaryOperatorKind.Divide, cleared, K(1L << (n - 1))), K(2));
        }

        var result = Temp(type);
        var remaining = Temp(UType.Int);
        Store(result, Read(value));
        Store(remaining, Read(Binary(BinaryOperatorKind.And, count, Constant(bits - 1, null, at, UType.Int), UType.Int, at)));
        var top = s.NewLabel("shift"); var end = s.NewLabel("endshift");
        s.Mark(top);
        s.JumpIfNot(CallMath("UKismetMathLibrary", "Greater_IntInt", remaining.Expr(s), S.Int(0)), end);
        Store(result, Read(left ? Op(BinaryOperatorKind.Multiply, result, K(2))
            : Op(BinaryOperatorKind.Divide, Op(BinaryOperatorKind.And, result, K(~1L)), K(2))));
        Store(remaining, Read(Binary(BinaryOperatorKind.Subtract, remaining, Constant(1, null, at, UType.Int), UType.Int, at)));
        s.Jump(top);
        s.Mark(end);
        return result;
    }

    Value Step(Value v, bool increment, IOperation at) =>
        Binary(increment ? BinaryOperatorKind.Add : BinaryOperatorKind.Subtract, v, Constant(1, null, at, v.Type == UType.Float ? UType.Float : v.Type == UType.Double ? UType.Double : v.Type == UType.Int64 ? UType.Int64 : v.Type == UType.Byte ? UType.Byte : UType.Int), v.Type, at);

    Value Unary(IUnaryOperation u)
    {
        var v = Lower(u.Operand);
        switch (u.OperatorKind)
        {
            case UnaryOperatorKind.Not: return new RValue(CallMath("UKismetMathLibrary", "Not_PreBool", Read(v)), UType.Bool);
            case UnaryOperatorKind.Plus: return v;
            case UnaryOperatorKind.Minus:
                return Binary(BinaryOperatorKind.Subtract, Constant(0, null, u, v.Type), v, v.Type, u);
            case UnaryOperatorKind.BitwiseNegation:
                return new RValue(CallMath("UKismetMathLibrary", v.Type == UType.Int64 ? "Not_Int64" : "Not_Int", Read(v)), v.Type);
        }
        throw Error(u, $"operator {u.OperatorKind} is not supported");
    }

    // ------------------------------------------------------------------- conversions

    Value Convert(IConversionOperation c)
    {
        if (c.OperatorMethod != null && Symbols.IntrinsicId(c.OperatorMethod) is { } id)
            return Intrinsic(id, c, null, new[] { c.Operand })!;
        var to = sym.Map(c.Type);
        var v = Lower(c.Operand);
        if (to == null)
        {
            if (c.Type?.SpecialType == SpecialType.System_Object || c.Type?.TypeKind == TypeKind.Interface && v.Type is not UType.Object)
                throw Error(c, "boxing/object conversions are not supported");
            return v;
        }
        return new RValue(CoerceExpr(v, to, c, explicitCast: !c.IsImplicit), to);
    }

    KismetExpression Coerce(Value v, UType to, IOperation at) => CoerceExpr(v, to, at, explicitCast: false);

    KismetExpression CoerceExpr(Value v, UType to, IOperation at, bool explicitCast)
    {
        var from = v.Type;
        var x = Read(v);
        if (from.Equals(to)) return x;
        // Re-emit constants directly in the target type.
        if (x is EX_IntConst ic && to is UType.Prim) return Read(Constant(ic.Value, null, at, to));
        if (x is EX_DoubleConst dc && to is UType.Prim) return Read(Constant(dc.Value, null, at, to));
        if (x is EX_FloatConst fc && to is UType.Prim) return Read(Constant(fc.Value, null, at, to));
        if (x is EX_ByteConst bc && to is UType.Prim or UType.Enum) return Read(Constant(bc.Value, null, at, to));
        if (x is EX_Int64Const lc && to is UType.Prim) return Read(Constant(lc.Value, null, at, to));
        KismetExpression call(string fnName, KismetExpression a) => CallMath("UKismetMathLibrary", fnName, a);
        switch (from, to)
        {
            case (UType.Prim { Kind: "IntProperty" }, UType.Prim { Kind: "DoubleProperty" }): return call("Conv_IntToDouble", x);
            case (UType.Prim { Kind: "IntProperty" }, UType.Prim { Kind: "FloatProperty" }): return call("Conv_DoubleToFloat", call("Conv_IntToDouble", x));
            case (UType.Prim { Kind: "IntProperty" }, UType.Prim { Kind: "Int64Property" }): return call("Conv_IntToInt64", x);
            case (UType.Prim { Kind: "IntProperty" }, UType.Prim { Kind: "ByteProperty" }): return call("Conv_IntToByte", x);
            case (UType.Prim { Kind: "IntProperty" }, UType.Enum): return call("Conv_IntToByte", x);
            case (UType.Prim { Kind: "IntProperty" }, UType.Prim { Kind: "BoolProperty" }): return call("Conv_IntToBool", x);
            case (UType.Prim { Kind: "ByteProperty" } or UType.Enum, UType.Prim { Kind: "IntProperty" }): return call("Conv_ByteToInt", x);
            case (UType.Prim { Kind: "ByteProperty" } or UType.Enum, UType.Prim { Kind: "DoubleProperty" }): return call("Conv_ByteToDouble", x);
            case (UType.Prim { Kind: "ByteProperty" }, UType.Enum) or (UType.Enum, UType.Prim { Kind: "ByteProperty" }): return x;
            case (UType.Prim { Kind: "Int64Property" }, UType.Prim { Kind: "IntProperty" }): return call("Conv_Int64ToInt", x);
            case (UType.Prim { Kind: "UInt64Property" }, UType.Prim { Kind: "Int64Property" }): return x; // same size, used for equality only
            // Same 8 bytes, reinterpreted (Blueprints have no uint64 arithmetic): builds ids like FSWSessionUID.UID from a number.
            case (UType.Prim { Kind: "Int64Property" }, UType.Prim { Kind: "UInt64Property" }): return x;
            case (UType.Prim { Kind: "Int64Property" }, UType.Prim { Kind: "DoubleProperty" }): return call("Conv_Int64ToDouble", x);
            case (UType.Prim { Kind: "FloatProperty" }, UType.Prim { Kind: "DoubleProperty" }): return call("Conv_FloatToDouble", x);
            case (UType.Prim { Kind: "DoubleProperty" }, UType.Prim { Kind: "FloatProperty" }): return call("Conv_DoubleToFloat", x);
            case (UType.Prim { Kind: "DoubleProperty" }, UType.Prim { Kind: "IntProperty" }): return call("FTrunc", x);
            case (UType.Prim { Kind: "DoubleProperty" }, UType.Prim { Kind: "Int64Property" }): return call("FTrunc64", x);
            case (UType.Prim { Kind: "FloatProperty" }, UType.Prim { Kind: "IntProperty" }): return call("FTrunc", call("Conv_FloatToDouble", x));
            case (UType.Prim { Kind: "BoolProperty" }, UType.Prim { Kind: "IntProperty" }): return call("Conv_BoolToInt", x);
            case (UType.Prim { Kind: "StrProperty" }, UType.Prim { Kind: "NameProperty" }): return CallMath("UKismetStringLibrary", "Conv_StringToName", x);
            case (UType.Prim { Kind: "StrProperty" }, UType.Prim { Kind: "TextProperty" }): return CallMath("UKismetTextLibrary", "Conv_StringToText", x);
            case (UType.Object fo, UType.Object toObj):
                // Upcasts are free; downcasts check the class at runtime (null on failure).
                if (fo.ClassPath == toObj.ClassPath || !explicitCast && IsSubclass(fo.ClassPath, toObj.ClassPath) || x is EX_NoObject) return x;
                // To a Blueprint interface: implicit when C# knows the class implements it, else checked (see Implements).
                if (sym.InterfacePaths.Contains(toObj.ClassPath)) return explicitCast ? CastToInterface(x, toObj.ClassPath) : x;
                // From one: the object itself, checked against the class.
                return new EX_DynamicCast { ClassPtr = s.Ref(pkg.ImportClass(toObj.ClassPath)), Target = x };
            case (UType.Class, UType.Class): return x; // TSubclassOf variance is checked by C#
            case (UType.Class, UType.Object) or (UType.Object, UType.Class): return x; // a UClass is an object
            case (UType.SoftObject, UType.SoftObject) or (UType.SoftClass, UType.SoftClass): return x;
            case (UType.Object, UType.Interface) or (UType.Interface, UType.Object): return x;
            case (UType.WeakObject, UType.Object) or (UType.Object, UType.WeakObject): return x;
            case (UType.Struct a, UType.Struct b) when a.StructPath == b.StructPath: return x;
            case (UType.Delegate, UType.Delegate): return x;
            // A HashSet passed as a sequence (IEnumerable<T>): its elements as an array.
            case (UType.Set fromSet, UType.Array toArray) when fromSet.Element.Equals(toArray.Inner):
                return CopyToArray("Set_ToArray", AsVar(v), fromSet.Element).Expr(s);
        }
        if (from is UType.Object && to is UType.Object) return x;
        throw Error(at, $"cannot convert {from} to {to}");
    }

    bool IsSubclass(string cls, string ancestor) => this.cls.IsSubclass(cls, ancestor);

    FPackageIndex ClassImport(ITypeSymbol t, IOperation at) =>
        pkg.ImportClass(sym.ClassPath(t) ?? throw Error(at, $"'{t}' is not an Unreal class"));

    /// <summary>
    /// "Does the object implement this Blueprint interface?" (a bool). Not DynamicCast: cast to an interface, it writes a
    /// 16-byte interface value into its result, past the end of an object variable.
    /// </summary>
    KismetExpression Implements(KismetExpression obj, string interfacePath) =>
        CallMath("UKismetSystemLibrary", "DoesImplementInterface", obj, s.Object(pkg.ImportClass(interfacePath)));

    /// <summary>The object if it implements the interface, else null (a cast to a Blueprint interface).</summary>
    KismetExpression CastToInterface(KismetExpression obj, string interfacePath)
    {
        var held = Temp(new UType.Object("/Script/CoreUObject.Object"));
        Store(held, obj);
        return CallMath("UKismetMathLibrary", "SelectObject", held.Expr(s), S.NoObject(), Implements(held.Expr(s), interfacePath));
    }

    readonly Stack<Var> conditionalInstances = new();

    /// <summary>a?.B: evaluates B only when a is valid; as a value it is null/default otherwise.</summary>
    Value? ConditionalAccess(IConditionalAccessOperation ca, bool wantValue)
    {
        var receiver = AsVar(Lower(ca.Operation));
        // Fired?.Invoke(): an event is never null (no handlers just means nothing is called).
        if (receiver.Type is UType.MulticastDelegate)
        {
            conditionalInstances.Push(receiver);
            try { Effect(ca.WhenNotNull); }
            finally { conditionalInstances.Pop(); }
            return null;
        }
        var resultType = wantValue && ca.Type != null && ca.Type.SpecialType != SpecialType.System_Void ? sym.Map(ca.Type) : null;
        // x?.Member of a value type is a C# nullable value (int?...), which has no Unreal equivalent.
        if (wantValue && resultType == null && ca.Type != null && ca.Type.SpecialType != SpecialType.System_Void)
            throw Error(ca, $"'{ca.Type}' has no Unreal equivalent; check the object for null first instead of using ?. here");
        var result = resultType != null ? Temp(resultType) : null;
        if (result != null) Store(result, Read(Default(resultType!, ca)));
        var end = s.NewLabel("nullcheck");
        s.JumpIfNot(CallMath("UKismetSystemLibrary", "IsValid", receiver.Expr(s)), end);
        conditionalInstances.Push(receiver);
        try
        {
            if (result != null) Assign(result, ca.WhenNotNull);
            else Effect(ca.WhenNotNull);
        }
        finally { conditionalInstances.Pop(); }
        s.Mark(end);
        return result;
    }

    Value IsPattern(IIsPatternOperation ip) => Pattern(Lower(ip.Value), ip.Pattern, ip);

    Value Pattern(Value value, IPatternOperation pattern, IOperation ip)
    {
        switch (pattern)
        {
            case IDeclarationPatternOperation dp when dp.MatchedType != null:
            {
                var cast = dp.MatchedType.TypeKind == TypeKind.Interface && sym.ClassPath(dp.MatchedType) is { } iface
                    ? CastToInterface(Read(value), iface)
                    : new EX_DynamicCast { ClassPtr = s.Ref(ClassImport(dp.MatchedType, ip)), Target = Read(value) };
                Var target = dp.DeclaredSymbol is ILocalSymbol l ? DeclareLocal(l, ip) : Temp(new UType.Object(sym.ClassPath(dp.MatchedType)!));
                Store(target, cast);
                return new RValue(CallMath("UKismetSystemLibrary", "IsValid", target.Expr(s)), UType.Bool);
            }
            case ITypePatternOperation tp:
            {
                if (tp.MatchedType.TypeKind == TypeKind.Interface && sym.ClassPath(tp.MatchedType) is { } iface)
                    return new RValue(Implements(Read(value), iface), UType.Bool);
                var cast = new EX_DynamicCast { ClassPtr = s.Ref(ClassImport(tp.MatchedType, ip)), Target = Read(value) };
                return new RValue(CallMath("UKismetSystemLibrary", "IsValid", cast), UType.Bool);
            }
            case IConstantPatternOperation { Value.ConstantValue: { HasValue: true, Value: null } }:
                return IsNull(value, ip);
            case INegatedPatternOperation neg:
                return new RValue(CallMath("UKismetMathLibrary", "Not_PreBool", Read(Pattern(value, neg.Pattern, ip))), UType.Bool);
            case IConstantPatternOperation cp:
                return Compare(BinaryOperatorKind.Equals, value, Lower(cp.Value), ip);
            case IDiscardPatternOperation:
                return Constant(true, null, ip, UType.Bool);
            // var x: always matches, x is the value.
            case IDeclarationPatternOperation { MatchedType: null } vp:
                if (vp.DeclaredSymbol is ILocalSymbol vl) Store(DeclareLocal(vl, ip), Read(value));
                return Constant(true, null, ip, UType.Bool);
            case IDeclarationPatternOperation vp2 when value.Type is not (UType.Object or UType.Interface) && sym.Map(vp2.MatchedType!) is { } same && same.Equals(value.Type):
                if (vp2.DeclaredSymbol is ILocalSymbol vl2) Store(DeclareLocal(vl2, ip), Read(value));
                return Constant(true, null, ip, UType.Bool);
            // < 5, >= 10 ...
            case IRelationalPatternOperation rp:
                return Compare(rp.OperatorKind, value, Lower(rp.Value), ip);
            // and / or: both sides are tested (patterns have no side effects worth skipping).
            case IBinaryPatternOperation bp:
            {
                var left = AsVar(Pattern(value, bp.LeftPattern, ip));
                var right = Pattern(value, bp.RightPattern, ip);
                var fn = bp.OperatorKind == BinaryOperatorKind.And ? "BooleanAND" : "BooleanOR";
                return new RValue(CallMath("UKismetMathLibrary", fn, left.Expr(s), Read(right)), UType.Bool);
            }
        }
        throw Error(ip, "unsupported pattern");
    }

    // ------------------------------------------------------------------- profiling

    /// <summary>Seconds from the precise clock (GetAccurateRealTime: whole seconds plus the fraction).</summary>
    Value PreciseTime()
    {
        var f = LibFn("UGameplayStatics", "GetAccurateRealTime");
        var whole = Temp(UType.Int);
        var part = Temp(UType.Double);
        s.Emit(s.Context(s.Object(pkg.ImportDefaultObject(f.OwnerPath)),
            new EX_FinalFunction { StackNode = s.Ref(Import(f)), Parameters = new[] { whole.Expr(s), part.Expr(s) } }, null));
        return new RValue(CallMath("UKismetMathLibrary", "Add_DoubleDouble", CallMath("UKismetMathLibrary", "Conv_IntToDouble", whole.Expr(s)), part.Expr(s)), UType.Double);
    }

    LocalVar AsLocal(Value v)
    {
        var t = Temp(v.Type);
        Store(t, Read(v));
        return t;
    }

    // ------------------------------------------------------------------- coroutines

    Label? suspendLabel;
    readonly Dictionary<IOperation, (int State, Label Resume)> yields = new();

    static LocalVar CoroutineStateOf(MethodPlan p, ClassCompiler c, FPackageIndex fnIndex) =>
        new(p.StateName, UType.Int, fnIndex, Member: c.Blueprint.ClassIndex);

    LocalVar CoroutineState(MethodPlan p) => CoroutineStateOf(p, cls, fn.Index);

    /// <summary>
    /// The start of a coroutine's function: state 1 runs it from the top, state k + 2 resumes after its k-th yield, 0 (not
    /// running, or stopped) does nothing. Each yield sets the state, asks a timer to call the function again, and returns.
    /// </summary>
    void CoroutineDispatch(IOperation body)
    {
        suspendLabel = s.NewLabel("suspend");
        int k = 0;
        foreach (var y in body.Descendants().OfType<IReturnOperation>().Where(r => r.Kind == OperationKind.YieldReturn))
            yields[y] = (k++ + 2, s.NewLabel("resume"));
        var state = CoroutineState(plan);
        foreach (var (stateValue, resume) in yields.Values)
        {
            var next = s.NewLabel("dispatch");
            s.JumpIfNot(CallMath("UKismetMathLibrary", "EqualEqual_IntInt", state.Expr(s), S.Int(stateValue)), next);
            s.Jump(resume);
            s.Mark(next);
        }
        s.JumpIfNot(CallMath("UKismetMathLibrary", "EqualEqual_IntInt", state.Expr(s), S.Int(1)), suspendLabel);
    }

    /// <summary>yield return Coroutine.Wait(seconds) (game time, stops while paused) or yield return null (the next frame).</summary>
    void Yield(IReturnOperation y)
    {
        if (!plan.Coroutine || !yields.TryGetValue(y, out var step)) throw Error(y, "yield return only works in a coroutine (a method returning IEnumerator)");
        var value = StripConversions(y.ReturnedValue!);
        KismetExpression seconds;
        if (value.ConstantValue is { HasValue: true, Value: null }) seconds = S.Float(0);
        else if (value is IInvocationOperation wait && Symbols.IntrinsicId(wait.TargetMethod) == "co-wait")
            seconds = Coerce(Lower(wait.Arguments[0].Value), UType.Float, wait);
        else throw Error(y, "a coroutine can yield return Coroutine.Wait(seconds) or null (the next frame)");
        Store(CoroutineState(plan), S.Int(step.State));
        CallSdk("Coroutine", "ResumeAfter", y, S.Self(), S.Str(plan.Name), seconds);
        s.Jump(suspendLabel!);
        s.Mark(step.Resume);
    }

    /// <summary>The coroutine a Coroutine.Start/Stop/IsRunning argument names: a call of one of this object's IEnumerator methods.</summary>
    (MethodPlan Routine, IInvocationOperation Call) CoroutineCall(IOperation arg)
    {
        if (StripConversions(arg) is not IInvocationOperation call || !ClassCompiler.IsCoroutine(call.TargetMethod.OriginalDefinition))
            throw Error(arg, "pass a call of a coroutine (a method returning IEnumerator), e.g. Coroutine.Start(Countdown(3))");
        if (call.Instance is not (null or IInstanceReferenceOperation))
            throw Error(arg, "coroutines run on the object that declares them: start them from its own code");
        var routine = cls.Callable(call.TargetMethod, call);
        if (!routine.Coroutine || routine.Index == null) throw Error(arg, $"{call.TargetMethod.Name} can't run as a coroutine here");
        return (routine, call);
    }

    /// <summary>Calls a static method of an SDK class (compiled into this class).</summary>
    void CallSdk(string type, string method, IOperation at, params KismetExpression[] args)
    {
        var m = cls.Mod.Compilation.GetTypeByMetadataName($"NeoRune.{type}")?.GetMembers(method).OfType<IMethodSymbol>().FirstOrDefault()
            ?? throw Error(at, $"NeoRune.{type}.{method} is missing from the SDK");
        var target = cls.Callable(m, at);
        s.Emit(new EX_LocalFinalFunction { StackNode = target.Index!, Parameters = args });
    }

    // ------------------------------------------------------------------- LINQ

    /// <summary>
    /// LINQ over lists, arrays and sets runs right away as plain loops (nothing lazy, no iterator objects). The lambdas
    /// are inlined into the loop, so unlike other lambdas they can use the method's locals.
    /// </summary>
    Value? LinqCall(IInvocationOperation inv)
    {
        var m = inv.TargetMethod;
        if (m.ContainingType.ToDisplayString() != "System.Linq.Enumerable") return null;
        var args = inv.Arguments.OrderBy(a => a.Parameter?.Ordinal ?? 0).Select(a => a.Value).ToList();
        if (m.Name == "Range" && args.Count == 2)
        {
            var range = EmptyArray(new UType.Array(UType.Int));
            var start = AsVar(new RValue(Coerce(Lower(args[0]), UType.Int, args[0]), UType.Int));
            var n = AsVar(new RValue(Coerce(Lower(args[1]), UType.Int, args[1]), UType.Int));
            Count(n, i => Effect(ArrayCall("Array_Add", range, null, new[] { RefSafe(CallMath("UKismetMathLibrary", "Add_IntInt", start.Expr(s), i.Expr(s)), UType.Int) }), null));
            return range;
        }
        var source = Sequence(args[0]);
        var inner = ((UType.Array)source.Type).Inner;
        var fn = args.Count > 1 ? LinqLambda(args[1]) : null;
        Value Apply(LocalVar item, LocalVar index) => InlineLambda(fn!, item, index);
        LocalVar Result(UType type, Value initial) { var r = Temp(type); Store(r, Read(initial)); return r; }
        Value Int(int v) => Constant(v, null, inv, UType.Int);
        Value Bool(bool b) => Constant(b, null, inv, UType.Bool);
        LocalVar Copy() { var r = Temp(source.Type); Store(r, source.Expr(s)); return r; }
        void Add(LocalVar list, KismetExpression item) => Effect(ArrayCall("Array_Add", list, null, new[] { item }), null);
        KismetExpression Minus1(Var v) => CallMath("UKismetMathLibrary", "Subtract_IntInt", v.Expr(s), S.Int(1));

        switch (m.Name, args.Count, fn != null)
        {
            case ("Where", 2, true):
            {
                var result = EmptyArray(source.Type);
                Each(source, inner, (item, index, _) => If(Apply(item, index), () => Add(result, item.Expr(s))));
                return result;
            }
            case ("Select", 2, true):
            {
                var type = sym.Map(inv.Type) as UType.Array ?? throw Error(inv, $"Select can't produce '{inv.Type}'");
                var result = EmptyArray(type);
                Each(source, inner, (item, index, _) => Add(result, RefSafe(Coerce(Apply(item, index), type.Inner, inv), type.Inner)));
                return result;
            }
            case ("Any", 1, false):
                return Compare(BinaryOperatorKind.GreaterThan, CollectionValue("Array_Length", source, UType.Int, inv), Int(0), inv);
            case ("Count", 1, false):
                return CollectionValue("Array_Length", source, UType.Int, inv);
            case ("Any" or "All", 2, true):
            {
                // Any stops at the first match, All at the first miss.
                bool any = m.Name == "Any";
                var result = Result(UType.Bool, Bool(!any));
                Each(source, inner, (item, index, end) =>
                {
                    var test = Apply(item, index);
                    If(any ? test : Not(test), () => { Store(result, Read(Bool(any))); s.Jump(end); });
                });
                return result;
            }
            case ("Count", 2, true):
            {
                var result = Result(UType.Int, Int(0));
                Each(source, inner, (item, index, _) => If(Apply(item, index), () => Store(result, CallMath("UKismetMathLibrary", "Add_IntInt", result.Expr(s), S.Int(1)))));
                return result;
            }
            case ("First" or "FirstOrDefault" or "Last" or "LastOrDefault", 1 or 2, _):
            {
                // No element (or no match) gives the default value, for First as for FirstOrDefault.
                if (args.Count == 2 && fn == null) throw Error(args[1], $"{m.Name}(defaultValue) is not supported: check Any() first");
                bool first = m.Name.StartsWith("First");
                var result = Result(inner, Default(inner, inv));
                Each(source, inner, (item, index, end) =>
                {
                    void Take() { Store(result, item.Expr(s)); if (first) s.Jump(end); }
                    if (fn != null) If(Apply(item, index), Take); else Take();
                });
                return result;
            }
            case ("ElementAt" or "ElementAtOrDefault", 2, false):
            {
                var item = Temp(inner);
                Effect(ArrayCall("Array_Get", source, null, new[] { Coerce(Lower(args[1]), UType.Int, args[1]), item.Expr(s) }), null);
                return item;
            }
            case ("Contains", 2, false):
            {
                var found = Temp(UType.Bool);
                s.Emit(ArrayCall("Array_Contains", source, found, new[] { RefSafe(Coerce(Lower(args[1]), inner, args[1]), inner) }));
                return found;
            }
            case ("Sum" or "Average", 1 or 2, _):
            {
                var sumType = m.Name == "Average" ? UType.Double : sym.Map(inv.Type) ?? throw Error(inv, $"{m.Name} can't produce '{inv.Type}'");
                var sum = Result(sumType, Constant(0, null, inv, sumType));
                Each(source, inner, (item, index, _) => Store(sum, Coerce(Binary(BinaryOperatorKind.Add, sum, fn != null ? Apply(item, index) : item, sumType, inv), sumType, inv)));
                if (m.Name == "Sum") return sum;
                // The average of no elements is 0 (C# throws).
                var count = CollectionValue("Array_Length", source, UType.Int, inv);
                var avg = Result(UType.Double, Constant(0, null, inv, UType.Double));
                If(Compare(BinaryOperatorKind.GreaterThan, count, Int(0), inv),
                    () => Store(avg, Coerce(Binary(BinaryOperatorKind.Divide, sum, count, UType.Double, inv), UType.Double, inv)));
                return avg;
            }
            case ("Min" or "Max", 1 or 2, _):
            {
                // The smallest / largest value (of the selector when there is one); no elements give the default value.
                var type = sym.Map(inv.Type) ?? throw Error(inv, $"{m.Name} can't produce '{inv.Type}'");
                var best = Result(type, Default(type, inv));
                Each(source, inner, (item, index, _) =>
                {
                    var v = AsVar(fn != null ? Apply(item, index) : item);
                    var better = Compare(m.Name == "Min" ? BinaryOperatorKind.LessThan : BinaryOperatorKind.GreaterThan, v, best, inv);
                    var isFirst = Compare(BinaryOperatorKind.Equals, index, Int(0), inv);
                    If(new RValue(CallMath("UKismetMathLibrary", "BooleanOR", Read(isFirst), Read(better)), UType.Bool), () => Store(best, Coerce(v, type, inv)));
                });
                return best;
            }
            case ("ToList" or "ToArray" or "AsEnumerable", 1, false):
                return Copy();
            case ("Reverse", 1, false):
            {
                var result = Copy();
                Effect(ArrayCall("Array_Reverse", result, null, Array.Empty<KismetExpression>()), null);
                return result;
            }
            case ("Distinct", 1, false):
            {
                var result = EmptyArray(source.Type);
                Each(source, inner, (item, _, _) => Effect(ArrayCall("Array_AddUnique", result, null, new[] { item.Expr(s) }), null));
                return result;
            }
            case ("Skip" or "Take", 2, false):
            {
                var n = AsVar(new RValue(Coerce(Lower(args[1]), UType.Int, args[1]), UType.Int));
                var result = EmptyArray(source.Type);
                bool skip = m.Name == "Skip";
                Each(source, inner, (item, index, end) =>
                {
                    if (skip) If(Compare(BinaryOperatorKind.GreaterThanOrEqual, index, n, inv), () => Add(result, item.Expr(s)));
                    else { If(Compare(BinaryOperatorKind.GreaterThanOrEqual, index, n, inv), () => s.Jump(end)); Add(result, item.Expr(s)); }
                });
                return result;
            }
            case ("OrderBy" or "OrderByDescending", 2, true):
            {
                // Insertion sort on the keys, swapping the items along: stable like LINQ, fine for lists of a few hundred.
                var keyType = sym.Map(fn!.Symbol.ReturnType) ?? throw Error(args[1], $"can't sort by '{fn.Symbol.ReturnType}'");
                var result = Copy();
                var keys = EmptyArray(new UType.Array(keyType));
                Each(source, inner, (item, index, _) => Add(keys, RefSafe(Coerce(Apply(item, index), keyType, inv), keyType)));
                var a = Temp(keyType); var b = Temp(keyType);
                var count = AsVar(CollectionValue("Array_Length", keys, UType.Int, inv));
                var i = Result(UType.Int, Int(1));
                var j = Temp(UType.Int);
                var outerTop = s.NewLabel("sort"); var outerEnd = s.NewLabel("endsort");
                var innerTop = s.NewLabel("sift"); var innerEnd = s.NewLabel("endsift");
                s.Mark(outerTop);
                s.JumpIfNot(Read(Compare(BinaryOperatorKind.LessThan, i, count, inv)), outerEnd);
                Store(j, i.Expr(s));
                s.Mark(innerTop);
                s.JumpIfNot(Read(Compare(BinaryOperatorKind.GreaterThan, j, Int(0), inv)), innerEnd);
                Effect(ArrayCall("Array_Get", keys, null, new[] { Minus1(j), a.Expr(s) }), null);
                Effect(ArrayCall("Array_Get", keys, null, new[] { j.Expr(s), b.Expr(s) }), null);
                // Move back while the previous key sorts strictly after this one, so equal keys keep their order.
                s.JumpIfNot(Read(Compare(m.Name == "OrderBy" ? BinaryOperatorKind.GreaterThan : BinaryOperatorKind.LessThan, a, b, inv)), innerEnd);
                Effect(ArrayCall("Array_Swap", keys, null, new[] { Minus1(j), j.Expr(s) }), null);
                Effect(ArrayCall("Array_Swap", result, null, new[] { Minus1(j), j.Expr(s) }), null);
                Store(j, Minus1(j));
                s.Jump(innerTop);
                s.Mark(innerEnd);
                Store(i, CallMath("UKismetMathLibrary", "Add_IntInt", i.Expr(s), S.Int(1)));
                s.Jump(outerTop);
                s.Mark(outerEnd);
                return result;
            }
        }
        throw Error(inv, $"LINQ {m.Name} is not supported with these arguments (supported: Where, Select, Any, All, Count, First, Last, ElementAt, Contains, Sum, Average, Min, Max, OrderBy, OrderByDescending, Distinct, Skip, Take, Reverse, ToList, ToArray, Range)");
    }

    /// <summary>A new, empty array temp (temps keep their value between loop iterations, so it's cleared first).</summary>
    LocalVar EmptyArray(UType type)
    {
        var result = Temp(type);
        Effect(ArrayCall("Array_Clear", result, null, Array.Empty<KismetExpression>()), null);
        return result;
    }

    /// <summary>A LINQ source as an array: lists and arrays as they are, a HashSet copied to an array.</summary>
    Var Sequence(IOperation op)
    {
        var v = Lower(StripConversions(op));
        return v.Type switch
        {
            UType.Array => AsVar(v),
            UType.Set set => CopyToArray("Set_ToArray", AsVar(v), set.Element),
            _ => throw Error(op, "LINQ works over lists, arrays and sets (loop over a Dictionary with foreach)"),
        };
    }

    IAnonymousFunctionOperation? LinqLambda(IOperation op) => StripConversions(op) switch
    {
        IDelegateCreationOperation { Target: IAnonymousFunctionOperation lambda } => lambda,
        IDelegateCreationOperation => throw Error(op, "pass a lambda (x => ...) here, not a method name"),
        _ => null,
    };

    /// <summary>A LINQ lambda's value for one element: its parameters are the loop's item (and index).</summary>
    Value InlineLambda(IAnonymousFunctionOperation fn, LocalVar item, LocalVar index)
    {
        var ps = fn.Symbol.Parameters;
        locals[ps[0]] = item;
        if (ps.Length > 1) locals[ps[1]] = index;
        if (fn.Body.Operations is not [IReturnOperation { ReturnedValue: { } value }])
            throw Error(fn, "LINQ lambdas must be a single expression (x => ...)");
        return Lower(value);
    }

    /// <summary>Runs body for each element of an array (by index); body gets the item, the index and the loop's end label.</summary>
    void Each(Var list, UType inner, Action<LocalVar, LocalVar, Label> body)
    {
        var item = Temp(inner);
        var count = Temp(UType.Int);
        Effect(ArrayCall("Array_Length", list, count, Array.Empty<KismetExpression>()), count);
        Count(count, (index, end) => { Effect(ArrayCall("Array_Get", list, null, new[] { index.Expr(s), item.Expr(s) }), null); body(item, index, end); });
    }

    void Count(Var count, Action<LocalVar> body) => Count(count, (index, _) => body(index));

    /// <summary>for (index = 0; index &lt; count; index++) body(index, end label).</summary>
    void Count(Var count, Action<LocalVar, Label> body)
    {
        var index = Temp(UType.Int);
        Store(index, S.Int(0));
        var top = s.NewLabel("linq"); var end = s.NewLabel("endlinq");
        s.Mark(top);
        s.JumpIfNot(CallMath("UKismetMathLibrary", "Less_IntInt", index.Expr(s), count.Expr(s)), end);
        body(index, end);
        Store(index, CallMath("UKismetMathLibrary", "Add_IntInt", index.Expr(s), S.Int(1)));
        s.Jump(top);
        s.Mark(end);
    }

    void If(Value condition, Action then)
    {
        var skip = s.NewLabel("linqif");
        s.JumpIfNot(Read(condition), skip);
        then();
        s.Mark(skip);
    }

    Value Not(Value b) => new RValue(CallMath("UKismetMathLibrary", "Not_PreBool", Read(b)), UType.Bool);
}
