using System;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows.Forms;

static class CheckSelectedText
{
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();

    [STAThread]
    static int Main(string[] args)
    {
        try
        {
            var exe = Assembly.LoadFrom(args[0]);
            using (var resource = exe.GetManifestResourceStream("ScreenTranslator.dll"))
            using (var data = new MemoryStream())
            using (var form = new Form { Text = "Проверка выделения", TopMost = true })
            {
                resource.CopyTo(data);
                var reader = Assembly.Load(data.ToArray()).GetType("SelectedText");
                const BindingFlags Methods = BindingFlags.Static | BindingFlags.NonPublic;
                var method = reader.GetMethod("Read", Methods);
                var edit = new TextBox { Multiline = true, Dock = DockStyle.Fill, Text = "Первое второе третье" };
                form.Controls.Add(edit);
                int result = 1;
                form.Shown += async (sender, e) => {
                    try
                    {
                        form.Activate();
                        edit.Focus();
                        for (int attempt = 0; attempt < 20 && GetForegroundWindow() != form.Handle; attempt++)
                            await Task.Delay(100);
                        if (GetForegroundWindow() != form.Handle) throw new Exception("Test window did not receive focus.");
                        edit.Select(7, 6);
                        int pid = System.Diagnostics.Process.GetCurrentProcess().Id;
                        var selected = await (Task<string>)method.Invoke(null, new object[] { pid });
                        if (selected != "второе") throw new Exception("Unexpected selection: " + selected);
                        edit.Select(7, 0);
                        if (await (Task<string>)method.Invoke(null, new object[] { pid }) != null)
                            throw new Exception("Caret was reported as selected text.");
                        Console.WriteLine("Read only the selected text and ignored an empty selection.");
                        if (args.Length == 1) { result = 0; return; }
                        var original = Clipboard.GetDataObject();
                        try
                        {
                            Clipboard.SetDataObject("Проверка буфера", true, 10, 50);
                            edit.Select(7, 6);
                            var copied = await (Task<string>)reader.GetMethod("CopyFrom", Methods)
                                .Invoke(null, new object[] { form.Handle, pid });
                            if (copied != "второе" || Clipboard.GetText() != "Проверка буфера")
                                throw new Exception("Copy fallback failed: selection OK = " + (copied == "второе") +
                                    ", clipboard restored = " + (Clipboard.GetText() == "Проверка буфера"));
                        }
                        finally
                        {
                            if (original == null) Clipboard.Clear();
                            else Clipboard.SetDataObject(original, false, 10, 50);
                        }
                        Console.WriteLine("Copy fallback returned the selection and restored the clipboard.");
                        result = 0;
                    }
                    catch (Exception error) { Console.Error.WriteLine(error); }
                    finally { form.Close(); }
                };
                Application.Run(form);
                return result;
            }
        }
        catch (Exception error) { Console.Error.WriteLine(error); return 1; }
    }
}
