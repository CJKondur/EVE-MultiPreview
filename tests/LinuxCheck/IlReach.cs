using System.Reflection;
using System.Reflection.Emit;

namespace EveMultiPreview.LinuxChecks;

/// <summary>What code of the Linux app's assembly can run from some starting methods: the calls, object creations and
/// method references (lambdas) in their IL, followed through the assembly, with interface and virtual calls taken to every
/// implementation in it. Calls into other assemblies are recorded but not followed; a delegate's Invoke is not followed
/// either (the lambda that fills it is reached where it is made). An over-approximation of what the code can do.</summary>
internal sealed class IlReach
{
    private static readonly Dictionary<short, OpCode> OpCodesByValue = typeof(OpCodes)
        .GetFields(BindingFlags.Public | BindingFlags.Static).Select(f => (OpCode)f.GetValue(null)!).ToDictionary(o => o.Value);

    private const BindingFlags All = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;

    private readonly Assembly _asm;
    private readonly Func<MethodBase, bool> _follow;
    private readonly Type[] _types;
    private readonly Dictionary<MethodBase, MethodBase?> _parent = new();
    private readonly Queue<MethodBase> _queue = new();

    /// <param name="follow">False for a method whose body is not looked into (it is still recorded as reached).</param>
    public IlReach(Assembly asm, Func<MethodBase, bool> follow)
    {
        _asm = asm;
        _follow = follow;
        _types = asm.GetTypes();
    }

    public IReadOnlyCollection<MethodBase> Reached => _parent.Keys;

    public static IEnumerable<MethodBase> MethodsOf(Type t) =>
        t.GetMethods(All).Cast<MethodBase>().Concat(t.GetConstructors(All)).Concat(t.TypeInitializer is { } c ? new[] { c } : Array.Empty<MethodBase>());

    /// <summary>The type a compiler-made type (a lambda's closure, an iterator) belongs to.</summary>
    public static Type Outermost(Type t)
    {
        while (t.DeclaringType != null) t = t.DeclaringType;
        return t;
    }

    public void Add(MethodBase root, MethodBase? from = null)
    {
        root = Normalize(root);
        if (_parent.ContainsKey(root)) return;
        _parent[root] = from;
        _queue.Enqueue(root);
    }

    public IlReach Run()
    {
        while (_queue.Count > 0)
        {
            var m = _queue.Dequeue();
            if (m.Module.Assembly != _asm) continue;
            foreach (var impl in Implementations(m)) Add(impl, m);
            if (!_follow(m)) continue;
            // An async method or iterator runs its body in a compiler-made MoveNext no IL names directly.
            if (m.GetCustomAttribute<System.Runtime.CompilerServices.StateMachineAttribute>() is { } sm
                && sm.StateMachineType.GetMethod("MoveNext", All) is { } moveNext)
                Add(moveNext, m);
            foreach (var callee in Callees(m)) Add(callee, m);
        }
        return this;
    }

    public bool Has(MethodBase m) => _parent.ContainsKey(Normalize(m));

    /// <summary>How <paramref name="m"/> was reached, from the root (for a failure message).</summary>
    public string PathTo(MethodBase m)
    {
        var steps = new List<string>();
        for (MethodBase? at = Normalize(m); at != null && steps.Count < 12; at = _parent.GetValueOrDefault(at)) steps.Add(Name(at));
        steps.Reverse();
        return string.Join(" -> ", steps);
    }

    public static string Name(MethodBase m) => $"{m.DeclaringType?.Name}.{m.Name}";

    private static MethodBase Normalize(MethodBase m)
    {
        if (m is MethodInfo { IsGenericMethod: true, IsGenericMethodDefinition: false } gm) m = gm.GetGenericMethodDefinition();
        if (m.DeclaringType is { IsGenericType: true, IsGenericTypeDefinition: false } dt)
        {
            try { m = MethodBase.GetMethodFromHandle(m.MethodHandle, dt.GetGenericTypeDefinition().TypeHandle) ?? m; }
            catch (ArgumentException) { }
        }
        return m;
    }

    private IEnumerable<MethodBase> Implementations(MethodBase m)
    {
        if (m is not MethodInfo mi || !(mi.IsVirtual || mi.IsAbstract)) yield break;
        var declaring = mi.DeclaringType!;
        if (declaring.IsInterface)
        {
            foreach (var t in _types)
            {
                if (t.IsInterface || t.ContainsGenericParameters && !t.IsGenericTypeDefinition) continue;
                Type? iface = t.GetInterfaces().FirstOrDefault(i => (i.IsGenericType ? i.GetGenericTypeDefinition() : i) == declaring);
                if (iface == null) continue;
                InterfaceMapping map;
                try { map = t.GetInterfaceMap(iface); } catch (ArgumentException) { continue; }
                for (int i = 0; i < map.InterfaceMethods.Length; i++)
                    if (map.InterfaceMethods[i].Name == mi.Name && map.TargetMethods[i].DeclaringType == t) yield return map.TargetMethods[i];
            }
        }
        else
        {
            var baseDef = mi.GetBaseDefinition();
            foreach (var t in _types)
                foreach (var cand in t.GetMethods(All))
                    if (cand.IsVirtual && cand != mi && cand.Name == mi.Name && SafeBase(cand) == baseDef) yield return cand;
        }
    }

    private static MethodInfo? SafeBase(MethodInfo m)
    {
        try { return m.GetBaseDefinition(); } catch (Exception) { return null; }
    }

    /// <summary>The methods the IL of <paramref name="m"/> names (call, callvirt, newobj, ldftn, ldvirtftn).</summary>
    public static IEnumerable<MethodBase> Callees(MethodBase m)
    {
        byte[]? il;
        try { il = m.GetMethodBody()?.GetILAsByteArray(); } catch (Exception) { il = null; }
        if (il == null) yield break;
        Type[]? typeArgs = m.DeclaringType is { IsGenericType: true } dt ? dt.GetGenericArguments() : null;
        Type[]? methodArgs = m is MethodInfo { IsGenericMethod: true } gm ? gm.GetGenericArguments() : null;
        int pos = 0;
        while (pos < il.Length)
        {
            short value = il[pos++];
            if (value == 0xFE) value = (short)(0xFE00 | il[pos++]);
            if (!OpCodesByValue.TryGetValue(value, out var op)) yield break;   // not IL we know: stop reading this body
            int operand = pos;
            pos += op.OperandType switch
            {
                OperandType.InlineNone => 0,
                OperandType.ShortInlineBrTarget or OperandType.ShortInlineI or OperandType.ShortInlineVar => 1,
                OperandType.InlineVar => 2,
                OperandType.InlineI8 or OperandType.InlineR => 8,
                OperandType.InlineSwitch => 4 + 4 * BitConverter.ToInt32(il, operand),
                _ => 4,
            };
            if (op.OperandType != OperandType.InlineMethod) continue;
            MethodBase? callee = null;
            try { callee = m.Module.ResolveMethod(BitConverter.ToInt32(il, operand), typeArgs, methodArgs); }
            catch (Exception) { }
            if (callee != null) yield return callee;
        }
    }
}
