using System.Text;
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
