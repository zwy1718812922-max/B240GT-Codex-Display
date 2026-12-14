using System.Xml.Linq;

namespace B240GTControl;

internal static class DashboardLogon
{
    internal const string TaskName = "B240GT Codex Quota Display";
    private static readonly XNamespace Ns = "http://schemas.microsoft.com/windows/2004/02/mit/task";

    internal static bool ReadEnabled(string xml)
    {
        var task = XDocument.Parse(xml).Root!;
        if ((bool?)task.Element(Ns + "Settings")?.Element(Ns + "Enabled") == false)
            return false;
        return task.Element(Ns + "Triggers")?.Elements(Ns + "LogonTrigger")
            .Any(t => (bool?)t.Element(Ns + "Enabled") != false) == true;
    }

    public static bool QueryOrUpdate(bool? desired = null)
    {
        // Only update the existing per-user dashboard, never the elevated recovery task.
        dynamic service = Activator.CreateInstance(Type.GetTypeFromProgID("Schedule.Service", true)!)!;
        service.Connect();
        dynamic folder = service.GetFolder("\\");
        dynamic task = folder.GetTask(TaskName);
        if (desired is not null)
        {
            dynamic definition = task.Definition;
            dynamic triggers = definition.Triggers;
            var found = false;
            for (int i = 1; i <= (int)triggers.Count; i++)
            {
                dynamic trigger = triggers[i];
                if ((int)trigger.Type != 9) continue; // TASK_TRIGGER_LOGON
                trigger.Enabled = desired.Value;
                found = true;
            }
            if (!found)
                throw new InvalidOperationException("后台任务缺少登录触发器，请修复安装。");
            definition.Settings.Enabled = true;
            // TASK_UPDATE | TASK_IGNORE_REGISTRATION_TRIGGERS; TASK_LOGON_INTERACTIVE_TOKEN.
            task = folder.RegisterTaskDefinition(TaskName, definition, 4 | 32,
                definition.Principal.UserId, null, 3, null);
        }
        return ReadEnabled((string)task.Xml);
    }
}

