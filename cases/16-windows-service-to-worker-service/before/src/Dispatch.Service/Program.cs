using System.ServiceProcess;

namespace Dispatch
{
    internal static class Program
    {
        // Installed on the server with:  sc create Dispatch binPath= "C:\Services\Dispatch\Dispatch.Service.exe"
        private static void Main()
        {
            ServiceBase.Run(new DispatchService());
        }
    }
}
