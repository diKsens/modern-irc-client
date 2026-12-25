using System.Text;
using Eagle._Components.Public;
using Eagle._Components.Public.Delegates;
using Eagle._Containers.Public;
using Eagle._Interfaces.Public;
using IronPython.Hosting;
using IronPython.Runtime.Exceptions;
using Jint;
using Engine = Jint.Engine;
using Jint.Native;
using Jint.Runtime;
using Microsoft.Scripting;
using Microsoft.Scripting.Hosting;

namespace IrcClient.Scripting;

/// <summary>Eine Skriptsprache. Alle Aufrufe außer <see cref="Abort"/> kommen aus dem Thread des Skripts.</summary>
internal interface IScriptEngine
{
    void Load(string source);
    void Invoke(object callback, ScriptEventArgs e);
    /// <summary>Bricht laufenden Code aus einem anderen Thread ab.</summary>
    void Abort();
    string Describe(Exception error);
}

internal sealed class JavaScriptEngine : IScriptEngine
{
    private readonly AbortConstraint _abort = new();
    private readonly Engine _engine;

    public JavaScriptEngine(ScriptHost host)
    {
        _engine = new Engine(options => options.LimitRecursion(500).LimitMemory(128_000_000).Constraint(_abort));
        _engine.SetValue("irc", new JavaScriptApi(host));
        _engine.SetValue("console", new { log = new Action<object?>(host.Api.echo) });
    }

    public void Load(string source) => _engine.Execute(source);

    public void Invoke(object callback, ScriptEventArgs e) => _engine.Invoke((JsValue)callback, e);

    public void Abort() => _abort.Requested = true;

    public string Describe(Exception error) => error switch
    {
        JavaScriptException js => T("Zeile {0}: {1}", js.Location.Start.Line, js.Message),
        _ => error.Message,
    };

    private sealed class AbortConstraint : Constraint
    {
        public volatile bool Requested;

        public override void Reset() => Requested = false;

        public override void Check()
        {
            if (Requested) throw new TimeoutException();
        }
    }
}

internal sealed class PythonEngine : IScriptEngine
{
    private readonly ScriptEngine _engine = Python.CreateEngine();
    private readonly ScriptScope _scope;
    private readonly string _name;
    private volatile bool _abort;

    public PythonEngine(ScriptHost host)
    {
        _name = host.Name;
        _scope = _engine.CreateScope();
        _scope.SetVariable("irc", new PythonApi(host));
        var output = new EchoWriter(host.Api);
        _engine.Runtime.IO.SetOutput(Stream.Null, output);
        _engine.Runtime.IO.SetErrorOutput(Stream.Null, output);
    }

    public void Load(string source) => Run(() => _engine.CreateScriptSourceFromString(source, _name, SourceCodeKind.File).Execute(_scope));

    public void Invoke(object callback, ScriptEventArgs e) => Run(() => _engine.Operations.Invoke(callback, e));

    public void Abort() => _abort = true;

    public string Describe(Exception error) => error is SyntaxErrorException syntax
        ? T("Zeile {0}: {1}", syntax.Line, syntax.Message)
        : _engine.GetService<ExceptionOperations>().FormatException(error).Trim();

    private void Run(Action action)
    {
        _abort = false;
        _engine.SetTrace(Trace); // Wird vor jeder Zeile aufgerufen, damit sich Endlosschleifen abbrechen lassen.
        action();
    }

    private TracebackDelegate Trace(TraceBackFrame frame, string result, object payload) =>
        _abort ? throw new TimeoutException() : Trace;

    /// <summary>Leitet print() zeilenweise in das aktuelle Fenster.</summary>
    private sealed class EchoWriter(ScriptApi api) : StringWriter
    {
        private readonly StringBuilder _line = new();

        public override Encoding Encoding => Encoding.UTF8;

        public override void Write(char value)
        {
            if (value == '\n')
            {
                api.echo(_line.ToString().TrimEnd('\r'));
                _line.Clear();
            }
            else _line.Append(value);
        }

        public override void Write(string? value)
        {
            foreach (var c in value ?? "") Write(c);
        }

        public override void Write(char[] buffer, int index, int count)
        {
            for (var i = index; i < index + count; i++) Write(buffer[i]);
        }
    }
}

internal sealed class TclEngine : IScriptEngine
{
    private static string Usage =>
        T("irc command name proc | irc on ereignis proc | irc menu menü titel proc | irc msg ziel text | irc notice ziel text | irc reply text | irc exec zeile | irc echo text | irc users channel | irc channels | irc me | irc network | irc channel");

    private readonly ScriptHost _host;
    private readonly Interpreter _interpreter;
    private readonly ExecuteCallback _callback; // Hält den Delegaten am Leben.

    public TclEngine(ScriptHost host)
    {
        _host = host;
        Result result = null!;
        _interpreter = Interpreter.Create(ref result) ?? throw new InvalidOperationException(T("Tcl startet nicht: {0}", result));
        _callback = Execute;
        long token = 0;
        Check(_interpreter.AddExecuteCallback("irc", _callback, null, ref token, ref result), result);
    }

    public void Load(string source) => Evaluate(source);

    public void Invoke(object callback, ScriptEventArgs e)
    {
        // Fremder Text wird nur über Variablen übergeben und nie Teil des Skripts, sonst wäre er ausführbar.
        SetVariable("irc_proc", (string)callback);
        SetVariable("irc_nick", e.nick);
        SetVariable("irc_channel", e.channel);
        SetVariable("irc_text", e.text);
        Evaluate("$::irc_proc $::irc_nick $::irc_channel $::irc_text");
    }

    public void Abort()
    {
        Result error = null!;
        _interpreter.CancelAnyEvaluate(T("Zeitlimit"), CancelFlags.Unwind | CancelFlags.Global, ref error);
    }

    public string Describe(Exception error) => error.Message;

    private void SetVariable(string name, string value)
    {
        Result error = null!;
        Check(_interpreter.SetVariableValue(VariableFlags.GlobalOnly, name, value, null, ref error), error);
    }

    private void Evaluate(string script)
    {
        Result result = null!, ignored = null!;
        _interpreter.ResetCancel(CancelFlags.Global | CancelFlags.IgnorePending, ref ignored);
        var line = 0;
        var code = _interpreter.EvaluateScript(script, ref result, ref line);
        if (code is not (ReturnCode.Ok or ReturnCode.Return)) throw new InvalidOperationException(line > 1 ? T("Zeile {0}: {1}", line, result) : $"{result}");
    }

    private static void Check(ReturnCode code, Result result)
    {
        if (code != ReturnCode.Ok) throw new InvalidOperationException($"{result}");
    }

    private ReturnCode Execute(Interpreter interpreter, IClientData clientData, ArgumentList arguments, ref Result result)
    {
        var args = arguments.Skip(1).Select(a => a.ToString()!).ToArray();
        var api = _host.Api;
        result = "";
        try
        {
            switch (args)
            {
                case ["command", var name, var proc]: _host.AddCommand(name, proc); break;
                case ["on", var kind, var proc]: _host.AddHandler(kind, proc); break;
                case ["menu", var kind, var title, var proc]: _host.AddMenu(kind, title, proc); break;
                case ["msg", var target, var text]: api.msg(target, text); break;
                case ["notice", var target, var text]: api.notice(target, text); break;
                case ["reply", var text]: api.reply(text); break;
                case ["exec", var line]: api.exec(line); break;
                case ["echo", var text]: api.echo(text); break;
                case ["users", var channel]: result = new StringList(api.users(channel)); break;
                case ["channels"]: result = new StringList(api.channels()); break;
                case ["me"]: result = api.me; break;
                case ["network"]: result = api.network; break;
                case ["channel"]: result = api.channel; break;
                default: result = T("So geht es: {0}", Usage); return ReturnCode.Error;
            }
            return ReturnCode.Ok;
        }
        catch (Exception ex)
        {
            result = ex.Message;
            return ReturnCode.Error;
        }
    }
}
