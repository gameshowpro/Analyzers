using System.Threading.Tasks;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using VerifyCS = GameShowPro.Analyzers.Test.Verifiers.CSharpCodeFixVerifier<
    GameShowPro.Analyzers.UseFieldKeywordAnalyzer,
    GameShowPro.Analyzers.CodeFixes.UseFieldKeywordCodeFixProvider>;

[assembly: Parallelize(Scope = ExecutionScope.MethodLevel)]

namespace GameShowPro.Analyzers.Test;

[TestClass]
public class UseFieldUnitTest
{
    // No diagnostics expected for auto-properties
    [TestMethod]
    public async Task TestAutoProperty_NoDiagnostic()
    {
        const string test = /* lang=c#-test */ """
namespace TestNamespace
{
    class TestClass
    {
        public int MyProperty { get; set; }
    }
}
""";
        await VerifyCS.VerifyAnalyzerAsync(test);
    }

    // No diagnostics expected for properties without backing fields
    [TestMethod]
    public async Task TestPropertyWithoutBackingField_NoDiagnostic()
    {
        const string test = /* lang=c#-test */ """
namespace TestNamespace
{
    class TestClass
    {
        public int MyProperty => 42;
    }
}
""";
        await VerifyCS.VerifyAnalyzerAsync(test);
    }

    [TestMethod]
    public async Task TestCodeFix_PreservesLogicInAccessors()
    {
        const string test = /* lang=c#-test */ """
namespace TestNamespace
{
    class TestClass
    {
        private int _count;

        public int {|GSP0001:Count|}
        {
            get { return _count; }
            set 
            { 
                if (value < 0) value = 0;
                _count = value; 
            }
        }
    }
}
""";
        const string fixedCode = /* lang=c#-test */ """
namespace TestNamespace
{
    class TestClass
    {

        public int Count
        {
            get { return field; }
            set 
            { 
                if (value < 0) value = 0;
                field = value; 
            }
        }
    }
}
""";
        await VerifyCS.VerifyCodeFixAsync(test, fixedCode);
    }

    // Test code fix preserves calculations in accessors
    [TestMethod]
    public async Task TestCodeFix_PreservesCalculationsInAccessors()
    {
        const string test = /* lang=c#-test */ """
namespace TestNamespace
{
    class TestClass
    {
        private int _count;

        public int {|GSP0001:Count|}
        {
            get { return _count * 2; }
            set { _count = value / 2; }
        }
    }
}
""";
        const string fixedCode = /* lang=c#-test */ """
namespace TestNamespace
{
    class TestClass
    {

        public int Count
        {
            get { return field * 2; }
            set { field = value / 2; }
        }
    }
}
""";
        await VerifyCS.VerifyCodeFixAsync(test, fixedCode);
    }

    // Test code fix with expression-bodied accessors
    [TestMethod]
    public async Task TestCodeFix_PreservesExpressionBodiedAccessors()
    {
        const string test = /* lang=c#-test */ """
namespace TestNamespace
{
    class TestClass
    {
        private string _name;

        public string {|GSP0001:Name|}
        {
            get => _name;
            set => _name = value;
        }
    }
}
""";
        const string fixedCode = /* lang=c#-test */ """
namespace TestNamespace
{
    class TestClass
    {

        public string Name
        {
            get => field;
            set => field = value;
        }
    }
}
""";
        await VerifyCS.VerifyCodeFixAsync(test, fixedCode);
    }

    // Test code fix replaces field references outside property
    [TestMethod]
    public async Task TestCodeFix_ReplacesFieldReferencesOutsideProperty()
    {
        const string test = /* lang=c#-test */ """
namespace TestNamespace
{
    class TestClass
    {
        private int _count;

        public int {|GSP0001:Count|}
        {
            get { return _count; }
            set { _count = value; }
        }

        public void Increment()
        {
            _count++;
        }

        public int GetDouble()
        {
            return _count * 2;
        }
    }
}
""";


        const string fixedCode = /* lang=c#-test */ """
namespace TestNamespace
{
    class TestClass
    {

        public int Count
        {
            get { return field; }
            set { field = value; }
        }

        public void Increment()
        {
            Count++;
        }

        public int GetDouble()
        {
            return Count * 2;
        }
    }
}
""";

        await VerifyCS.VerifyCodeFixAsync(test, fixedCode);
    }

    // Test code fix with field used as method parameter
    [TestMethod]
    public async Task TestCodeFix_ReplacesFieldUsedAsParameter()
    {
        const string test = /* lang=c#-test */ """
namespace TestNamespace
{
    class TestClass
    {
        private int _value;

        public int {|GSP0001:Value|}
        {
            get { return _value; }
            set { _value = value; }
        }

        public void DoSomething()
        {
            SomeMethod(_value);
        }

        private void SomeMethod(int x) { }
    }
}
""";


        const string fixedCode = /* lang=c#-test */ """
namespace TestNamespace
{
    class TestClass
    {

        public int Value
        {
            get { return field; }
            set { field = value; }
        }

        public void DoSomething()
        {
            SomeMethod(Value);
        }

        private void SomeMethod(int x) { }
    }
}
""";

        await VerifyCS.VerifyCodeFixAsync(test, fixedCode);
    }

    // Test code fix with field as first member (edge case that could cause InvalidCastException)
    [TestMethod]
    public async Task TestCodeFix_FieldAsFirstMember()
    {
        const string test = /* lang=c#-test */ """
namespace TestNamespace
{
    class TestClass
    {
        private int _count;

        public int {|GSP0001:Count|]
        {
            get { return _count; }
            set { _count = value; }
        }
    }
}
""";

    const string fixedCode = /* lang=c#-test */ """
namespace TestNamespace
{
    class TestClass
    {

        public int Count
        {
            get { return field; }
            set { field = value; }
        }
    }
}
""";

        await VerifyCS.VerifyCodeFixAsync(test, fixedCode);
    }

    // Test code fix with multiple fields (ensures we don't break member list)
    [TestMethod]
    public async Task TestCodeFix_WithMultipleFields()
    {
        const string test = /* lang=c#-test */ """
namespace TestNamespace
{
    class TestClass
    {
        private int _otherField;
        private int _count;

        public int {|GSP0001:Count|}
        {
            get { return _count; }
            set { _count = value; }
        }
    }
}
""";


        const string fixedCode = /* lang=c#-test */ """
namespace TestNamespace
{
    class TestClass
    {
        private int _otherField;

        public int Count
        {
            get { return field; }
            set { field = value; }
        }
    }
}
""";
        await VerifyCS.VerifyCodeFixAsync(test, fixedCode);
    }

    // Test code fix with field between two properties
    [TestMethod]
    public async Task TestCodeFix_FieldBetweenProperties()
    {
        const string test = /* lang=c#-test */ """
namespace TestNamespace
{
    class TestClass
    {
        public string Name { get; set; }
        
        private int _count;

        public int {|GSP0001:Count|}
        {
            get { return _count; }
            set { _count = value; }
        }

        public string Description { get; set; }
    }
}
""";


        const string fixedCode = /* lang=c#-test */ """
namespace TestNamespace
{
    class TestClass
    {
        public string Name { get; set; }

        public int Count
        {
            get { return field; }
            set { field = value; }
        }

        public string Description { get; set; }
    }
}
""";
        await VerifyCS.VerifyCodeFixAsync(test, fixedCode);
    }

    // Test code fix preserves blank line before field (regression test)
    [TestMethod]
    public async Task TestCodeFix_PreservesBlankLineBeforeField()
    {
        const string test = /* lang=c#-test */ """
namespace TestNamespace
{
    class TestClass
    {
        private void SomeOtherThing()
        {
            // Implementation here
        }

        private int _thisThing;

        public int {|GSP0001:ThisThing|}
        {
            get => _thisThing;
            set => _thisThing = value;
        }
    }
}
""";
            const string fixedCode = /* lang=c#-test */ """
namespace TestNamespace
{
    class TestClass
    {
        private void SomeOtherThing()
        {
            // Implementation here
        }

        public int ThisThing
        {
            get => field;
            set => field = value;
        }
    }
}
""";
        await VerifyCS.VerifyCodeFixAsync(test, fixedCode);
    }

    // Test code fix with attribute on property (ensures attribute spacing is preserved)
    [TestMethod]
    public async Task TestCodeFix_WithAttributeOnProperty()
    {
        const string test = /* lang=c#-test */ """
namespace TestNamespace
{
    class TestClass
    {
        private void SomeMethod() { }

        private int _value;
        [System.ComponentModel.DefaultValue(null)]
        public int {|GSP0001:Value|}
        {
            get => _value;
            set => _value = value;
        }
    }
}
""";


        const string fixedCode = /* lang=c#-test */ """
namespace TestNamespace
{
    class TestClass
    {
        private void SomeMethod() { }

        [System.ComponentModel.DefaultValue(null)]
        public int Value
        {
            get => field;
            set => field = value;
        }
    }
}
""";
        await VerifyCS.VerifyCodeFixAsync(test, fixedCode);
    }

    // Test code fix without attribute on property
    [TestMethod]
    public async Task TestCodeFix_WithoutAttributeOnProperty()
    {
        const string test = /* lang=c#-test */ """
namespace TestNamespace
{
    class TestClass
    {
        private void SomeMethod()
        { 
        }

        private int _value;
        public int {|GSP0001:Value|}
        {
            get => _value;
            set => _value = value;
        }
    }
}
""";


        const string fixedCode = /* lang=c#-test */ """
namespace TestNamespace
{
    class TestClass
    {
        private void SomeMethod()
        { 
        }

        public int Value
        {
            get => field;
            set => field = value;
        }
    }
}
""";

        await VerifyCS.VerifyCodeFixAsync(test, fixedCode);
    }

    // Test code fix with comment before field
    [TestMethod]
    public async Task TestCodeFix_PreservesCommentBeforeField()
    {
        const string test = /* lang=c#-test */ """
namespace TestNamespace
{
    class TestClass
    {
        private void SomeMethod() { }

        // This is a backing field
        private int _count;

        public int {|GSP0001:Count|}
        {
            get => _count;
            set => _count = value;
        }
    }
}
""";

        const string fixedCode = /* lang=c#-test */ """
namespace TestNamespace
{
    class TestClass
    {
        private void SomeMethod() { }

        // This is a backing field
        public int Count
        {
            get => field;
            set => field = value;
        }
    }
}
""";

        await VerifyCS.VerifyCodeFixAsync(test, fixedCode);
    }
}
