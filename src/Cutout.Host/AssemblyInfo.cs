using System.Runtime.CompilerServices;
using System.Windows;

// The tests reach a handful of pure helpers that have no business being public API — what a
// widget's settings payload comes out as, most of it. Opening the assembly to the test
// project is the smaller of the two costs; the alternative is either publishing internals
// nobody outside should call or leaving the one function that decides what every widget is
// told about itself with no test at all.
[assembly: InternalsVisibleTo("Cutout.Tests")]

[assembly:ThemeInfo(
    ResourceDictionaryLocation.None,            //where theme specific resource dictionaries are located
                                                //(used if a resource is not found in the page,
                                                // or application resource dictionaries)
    ResourceDictionaryLocation.SourceAssembly   //where the generic resource dictionary is located
                                                //(used if a resource is not found in the page,
                                                // app, or any theme specific resource dictionaries)
)]
