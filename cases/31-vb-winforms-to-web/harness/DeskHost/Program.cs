using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using Angebote;

// One workplace. Reads commands from standard input, one per line, fields separated by tabs:
//
//   show <form>                    create the form and show it, as Sub Main or a button would
//   set <form> <control> <text>    type into a text box or pick an entry of a list; refused if the control is disabled
//   click <form> <control>         press a button; refused if the button is disabled or hidden
//   get <form> <control>           the text of a control
//   enabled <form> <control>       true or false
//   rows <form> <control>          the rows of a list view, cells separated by |
//   close <form>                   close the form
//   forms                          the open forms
//   answer yes|no                  what the user will answer to the next question
//   dialogs                        the message boxes since the last call, M: for a message, F: for a question
//   call <module> <function> ...   call a function of a module, numbers in invariant notation
//
// It answers "ok<tab>text" or "err<tab>text". The regional settings are German, as on the workplaces.
static class Program
{
    sealed class Vertreter : IDialogVertreter
    {
        public readonly List<string> Gezeigt = new List<string>();
        public readonly Queue<bool> Antworten = new Queue<bool>();

        public void Meldung(string text) => Gezeigt.Add("M:" + text);

        public bool Frage(string text)
        {
            Gezeigt.Add("F:" + text);
            return Antworten.Count > 0 && Antworten.Dequeue();
        }
    }

    [STAThread]
    static int Main()
    {
        var culture = new CultureInfo(Environment.GetEnvironmentVariable("DESK_CULTURE") ?? "de-DE");
        Thread.CurrentThread.CurrentCulture = culture;
        Thread.CurrentThread.CurrentUICulture = culture;

        var utf8 = new UTF8Encoding(false);
        var input = new StreamReader(Console.OpenStandardInput(), utf8);
        var output = new StreamWriter(Console.OpenStandardOutput(), utf8) { AutoFlush = true, NewLine = "\n" };
        var dialogs = new Vertreter();
        Dialoge.Vertreter = dialogs;
        var assembly = typeof(Dialoge).Assembly;

        string line;
        while ((line = input.ReadLine()) != null)
        {
            var a = line.Split('\t').Select(Unescape).ToArray();
            try
            {
                string result = "";
                switch (a[0])
                {
                    case "show":
                        ((Form)Activator.CreateInstance(assembly.GetType("Angebote." + a[1], true))).Show();
                        break;
                    case "set":
                        Set(Find(a[1], a[2]), a[3]);
                        break;
                    case "click":
                    {
                        var button = (Button)Find(a[1], a[2]);
                        if (!button.Enabled || !button.Visible) throw new InvalidOperationException("disabled");
                        button.PerformClick();
                        break;
                    }
                    case "get":
                        result = Find(a[1], a[2]).Text;
                        break;
                    case "enabled":
                        result = Find(a[1], a[2]).Enabled ? "true" : "false";
                        break;
                    case "rows":
                        result = string.Join("\n", ((ListView)Find(a[1], a[2])).Items.Cast<ListViewItem>()
                            .Select(i => string.Join("|", i.SubItems.Cast<ListViewItem.ListViewSubItem>().Select(s => s.Text))));
                        break;
                    case "close":
                        FindForm(a[1]).Close();
                        break;
                    case "forms":
                        result = string.Join(",", Application.OpenForms.Cast<Form>().Select(f => f.GetType().Name));
                        break;
                    case "answer":
                        dialogs.Antworten.Enqueue(a[1] == "yes");
                        break;
                    case "dialogs":
                        result = string.Join("\n", dialogs.Gezeigt);
                        dialogs.Gezeigt.Clear();
                        break;
                    case "call":
                    {
                        var method = assembly.GetType("Angebote." + a[1], true).GetMethod(a[2], BindingFlags.Public | BindingFlags.Static);
                        var parameters = method.GetParameters();
                        var values = parameters.Select((p, i) => Convert.ChangeType(a[3 + i], p.ParameterType, CultureInfo.InvariantCulture)).ToArray();
                        result = Convert.ToString(method.Invoke(null, values), CultureInfo.InvariantCulture);
                        if (method.ReturnType == typeof(double)) result = ((double)method.Invoke(null, values)).ToString("R", CultureInfo.InvariantCulture);
                        break;
                    }
                    case "exit":
                        return 0;
                    default:
                        throw new InvalidOperationException("unknown command " + a[0]);
                }
                output.WriteLine("ok\t" + Escape(result));
            }
            catch (Exception e)
            {
                var inner = e is TargetInvocationException && e.InnerException != null ? e.InnerException : e;
                output.WriteLine("err\t" + Escape(inner is InvalidOperationException && inner.Message == "disabled" ? "disabled" : Describe(inner)));
            }
        }
        return 0;
    }

    static string Describe(Exception e)
    {
        var text = e.GetType().Name + ": " + e.Message;
        return e.InnerException == null ? text : text + " <- " + Describe(e.InnerException);
    }

    static Form FindForm(string name)
    {
        var form = Application.OpenForms.Cast<Form>().LastOrDefault(f => f.GetType().Name == name);
        if (form == null) throw new InvalidOperationException("no open form " + name);
        return form;
    }

    static Control Find(string form, string control)
    {
        var found = FindForm(form).Controls.Find(control, true);
        if (found.Length == 0) throw new InvalidOperationException("no control " + control + " on " + form);
        return found[0];
    }

    static void Set(Control control, string text)
    {
        if (!control.Enabled) throw new InvalidOperationException("disabled");
        if (control is ComboBox list)
        {
            // A drop-down list offers its entries and nothing else.
            var index = list.FindStringExact(text);
            if (index < 0) throw new InvalidOperationException("no entry " + text);
            list.SelectedIndex = index;
        }
        else
        {
            if (control is TextBox box && box.ReadOnly) throw new InvalidOperationException("disabled");
            control.Text = text;
        }
    }

    static string Escape(string s) => (s ?? "").Replace("\\", "\\\\").Replace("\t", "\\t").Replace("\r", "").Replace("\n", "\\n");

    static string Unescape(string s)
    {
        var b = new StringBuilder();
        for (var i = 0; i < s.Length; i++)
        {
            if (s[i] == '\\' && i + 1 < s.Length)
            {
                i++;
                b.Append(s[i] == 'n' ? '\n' : s[i] == 't' ? '\t' : s[i]);
            }
            else b.Append(s[i]);
        }
        return b.ToString();
    }
}
