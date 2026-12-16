using System;
using DCForge.Lib;

namespace DCForge.Tools
{
    internal static class Program
    {
        private static int Main(string[] args)
        {
            return VerifyExports.Run(args, Console.Out, Console.Error);
        }
    }
}
