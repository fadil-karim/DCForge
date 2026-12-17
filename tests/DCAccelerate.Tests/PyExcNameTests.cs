using System;
using DCAccelerate.Core;
using Xunit;

namespace DCAccelerate.Tests
{
    /// <summary>
    /// Py.ExcName - type(ex).__name__ as a pyMEP alert showed it. The names
    /// for .NET errors were read off IronPython 2.7.12 (see TopoAlignTests
    /// for the long list); these are the port's own error classes and the
    /// Revit-like case.
    /// </summary>
    public class PyExcNameTests
    {
        private sealed class RevitLikeException : Exception
        {
            public RevitLikeException(string m) : base(m) { }
        }

        [Fact]
        public void The_ports_own_errors_keep_their_python_names()
        {
            Assert.Equal("ValueError", Py.ExcName(new ValueError("m")));
            Assert.Equal("KeyError", Py.ExcName(new KeyError("m")));
            Assert.Equal("RuntimeError", Py.ExcName(new RuntimeError("m")));
            Assert.Equal("TypeError", Py.ExcName(new TypeError("m")));
            Assert.Equal("AttributeError", Py.ExcName(new AttributeError("m")));
            Assert.Equal("IndexError", Py.ExcName(new IndexError("m")));
            Assert.Equal("OverflowError", Py.ExcName(new OverflowError("m")));
            Assert.Equal("ZeroDivisionError", Py.ExcName(new ZeroDivisionError("m")));
        }

        [Fact]
        public void An_api_error_is_plainly_an_exception()
        {
            // every Revit API exception derives straight from System.Exception
            Assert.Equal("Exception", Py.ExcName(new RevitLikeException("revit says no")));
            Assert.Equal("SystemError", Py.ExcName(new InvalidOperationException("m")));
            Assert.Equal("ValueError", Py.ExcName(new ArgumentException("m")));
        }
    }
}
