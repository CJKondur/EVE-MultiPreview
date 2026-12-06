namespace EveMultiPreview.Tests;

/// <summary>P98 (1): <see cref="SourceText.StandsAlone"/> is what two "called unconditionally" source pins lean on.
/// It once accepted a call that opens an Allman block behind a condition ("if (x)" with the "{" on a line of its
/// own, or "if (x) {"), so such a pin could be passed by an if. These cases hold the helper itself: what it must
/// refuse, and what it must keep accepting. "§" marks where the call starts; it is not part of the code.</summary>
public class SourceTextTests
{
    private static bool StandsAlone(string marked)
    {
        int at = marked.IndexOf('§');
        return SourceText.StandsAlone(marked.Remove(at, 1), at);
    }

    [Theory]
    [InlineData("Foo();\n    §Bar();")]                          // after a statement
    [InlineData("{\n    §Bar();")]                              // after the "{" of a plain block
    [InlineData("}\n    §Bar();")]                              // after a block
    [InlineData("void M()\n{\n    §Bar();")]                    // a method's own brace is no condition
    [InlineData("Foo(); {\n    §Bar();")]                       // a bare block after a statement
    [InlineData("// if (x)\n    §Bar();")]                       // a comment line is not code
    [InlineData("Foo(); // if (x)\n    §Bar();")]                // nor is what follows "//"
    [InlineData("Foo();\n\n    // if (x)\n\n    §Bar();")]      // blank and comment lines between are skipped
    [InlineData("ifx();\n    §Bar();")]                         // a name that only starts like a keyword
    [InlineData("format(a);\n    §Bar();")]
    [InlineData("§Bar();")]                                     // the start of the text
    [InlineData("using (var a = B())\n{\n    §Bar();")]        // not a condition
    [InlineData("lock (a)\n{\n    §Bar();")]
    [InlineData("try\n{\n    §Bar();")]
    [InlineData("if (x) Foo();\n    §Bar();")]                     // a finished one-line conditional is no condition for what follows
    [InlineData("else Foo();\n    §Bar();")]
    [InlineData("if (x) { Foo(); }\n    §Bar();")]
    [InlineData("} catch (E) { Log(); }\n    §Bar();")]
    [InlineData("} while (x);\n    §Bar();")]
    [InlineData("if (a &&\n    b) Foo();\n    §Bar();")]          // ... over several lines too
    [InlineData("if (a &&\n    b)\n    Foo();\n    §Bar();")]
    [InlineData("Foo(a,\n    b);\n    §Bar();")]                   // a statement over several lines
    public void AcceptsACallThatIsTheFirstThingAfterAStatementOrABlockBoundary(string marked) =>
        Assert.True(StandsAlone(marked));

    [Theory]
    [InlineData("if (x)\n    §Bar();")]                          // a condition on the line above
    [InlineData("if (x)\n{\n    §Bar();")]                       // ... with the brace on a line of its own (the old hole)
    [InlineData("if (x) {\n    §Bar();")]                       // ... with the brace behind it
    [InlineData("if (x)\n// why\n{\n    §Bar();")]              // a comment between does not hide it
    [InlineData("if (x)\n\n{\n\n    §Bar();")]                   // nor do blank lines
    [InlineData("if (x) // why\n{\n    §Bar();")]
    [InlineData("else\n{\n    §Bar();")]
    [InlineData("else {\n    §Bar();")]
    [InlineData("} else {\n    §Bar();")]
    [InlineData("} else if (x)\n{\n    §Bar();")]
    [InlineData("for (var i = 0; i < n; i++)\n{\n    §Bar();")]
    [InlineData("foreach (var a in b)\n{\n    §Bar();")]
    [InlineData("while (x)\n{\n    §Bar();")]
    [InlineData("switch (x)\n{\n    §Bar();")]
    [InlineData("case 1:\n    §Bar();")]
    [InlineData("try\n{\n}\ncatch (Exception)\n{\n    §Bar();")]
    [InlineData("} catch (Exception) {\n    §Bar();")]
    [InlineData("Foo(); if (x)\n    §Bar();")]                  // a condition after a statement on the same line
    [InlineData("Foo(); §Bar();")]                              // not the first thing on its line
    [InlineData("if (x) §Bar();")]
    [InlineData("if (a &&\n    b)\n{\n    §Bar();")]             // a condition over several lines, brace on its own line
    [InlineData("if (a &&\n    b) {\n    §Bar();")]               // ... brace behind it
    [InlineData("if (a\n    && b) {\n    §Bar();")]
    [InlineData("if (a &&\n    b)\n    §Bar();")]                 // ... no brace
    [InlineData("} else if (a &&\n    b)\n{\n    §Bar();")]
    [InlineData("while (a &&\n    // why\n\n    b)\n{\n    §Bar();")]   // comment and blank lines inside the condition
    [InlineData("if (x) { Foo(); } else {\n    §Bar();")]          // a finished part, but the block that opens is a condition's
    public void RefusesACallThatSitsBehindAConditionOrOtherCode(string marked) =>
        Assert.False(StandsAlone(marked));
}
