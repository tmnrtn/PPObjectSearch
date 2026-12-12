using PPObjectSearch.Services;

namespace PPObjectSearch.Tests.Services;

/// <summary>A business rule's workflow XAML read as the designer's If / Else and actions.</summary>
public class BusinessRuleReaderTests
{
    private const string Crm = "Microsoft.Crm.Workflow, Version=9.0.0.0, Culture=neutral, PublicKeyToken=31bf3856ad364e35";

    private static string Reference(string type, string displayName, string arguments, string properties = "", string key = "") =>
        $"""
        <mxswa:ActivityReference {key}AssemblyQualifiedName="Microsoft.Crm.Workflow.Activities.{type}, {Crm}" DisplayName="{displayName}">
          <mxswa:ActivityReference.Arguments>{arguments}</mxswa:ActivityReference.Arguments>
          <mxswa:ActivityReference.Properties>{properties}</mxswa:ActivityReference.Properties>
        </mxswa:ActivityReference>
        """;

    private static string Literal(string result, string type, string value) =>
        Reference("EvaluateExpression", "EvaluateExpression", $"""
            <InArgument x:TypeArguments="x:String" x:Key="ExpressionOperator">CreateCrmType</InArgument>
            <InArgument x:TypeArguments="s:Object[]" x:Key="Parameters">[New Object() {"{"} Microsoft.Xrm.Sdk.Workflow.WorkflowPropertyType.{type}, "{value}", "{type}" {"}"}]</InArgument>
            <InArgument x:TypeArguments="s:Object" x:Key="TargetEntity">[CreatedEntities("primaryEntity#Temp")]</InArgument>
            <OutArgument x:TypeArguments="x:Object" x:Key="Result">[{result}]</OutArgument>
            """);

    private static string Get(string attribute, string value) => $"""
        <mxswa:GetEntityProperty Attribute="{attribute}" Entity="[InputEntities(&quot;primaryEntity&quot;)]" EntityName="account" Value="[{value}]">
          <mxswa:GetEntityProperty.TargetType>
            <InArgument x:TypeArguments="s:Type"><mxswa:ReferenceLiteral x:TypeArguments="s:Type" Value="x:Object" /></InArgument>
          </mxswa:GetEntityProperty.TargetType>
        </mxswa:GetEntityProperty>
        """;

    private static string Evaluate(string op, string operand, string? parameter, string result) =>
        Reference("EvaluateCondition", "EvaluateCondition", $"""
            <InArgument x:TypeArguments="mxsq:ConditionOperator" x:Key="ConditionOperator">{op}</InArgument>
            {(parameter is null ? "<x:Null x:Key=\"Parameters\" />" : $"<InArgument x:TypeArguments=\"s:Object[]\" x:Key=\"Parameters\">[New Object() {{ {parameter} }}]</InArgument>")}
            <InArgument x:TypeArguments="x:Object" x:Key="Operand">[{operand}]</InArgument>
            <OutArgument x:TypeArguments="x:Boolean" x:Key="Result">[{result}]</OutArgument>
            """);

    private static string Then(string name, string activities) =>
        Reference("Composite", name, "", $"""
            <sco:Collection x:TypeArguments="Variable" x:Key="Variables" />
            <sco:Collection x:TypeArguments="Activity" x:Key="Activities">{activities}</sco:Collection>
            """, key: "x:Key=\"Then\" ");

    private static string Branch(string name, string condition, string activities) =>
        Reference("ConditionBranch", name,
            $"""<InArgument x:TypeArguments="x:Boolean" x:Key="Condition">{condition}</InArgument>""",
            Then(name, activities) + """<x:Null x:Key="Else" /><x:Null x:Key="Description" />""");

    private const string Entity = "Entity=\"[InputEntities(&quot;primaryEntity&quot;)]\" EntityName=\"account\"";

    /// <summary>
    /// A rule as the designer saves it: "If credit limit contains data and category is Preferred,
    /// make credit hold required, lock name, set phone and show an error; else if no credit limit,
    /// hide fax; else unlock name and default the category".
    /// </summary>
    internal static readonly string Sample = $"""
        <Activity x:Class="XrmWorkflow1a2b3c4d5e6f47a8b9c0d1e2f3a4b5c6" xmlns="http://schemas.microsoft.com/netfx/2009/xaml/activities"
            xmlns:mcwb="clr-namespace:Microsoft.Crm.Workflow.BusinessEntities;assembly={Crm}"
            xmlns:mva="clr-namespace:Microsoft.VisualBasic.Activities;assembly=System.Activities, Version=4.0.0.0, Culture=neutral, PublicKeyToken=31bf3856ad364e35"
            xmlns:mxs="clr-namespace:Microsoft.Xrm.Sdk;assembly=Microsoft.Xrm.Sdk, Version=9.0.0.0, Culture=neutral, PublicKeyToken=31bf3856ad364e35"
            xmlns:mxsq="clr-namespace:Microsoft.Xrm.Sdk.Query;assembly=Microsoft.Xrm.Sdk, Version=9.0.0.0, Culture=neutral, PublicKeyToken=31bf3856ad364e35"
            xmlns:mxswa="clr-namespace:Microsoft.Xrm.Sdk.Workflow.Activities;assembly=Microsoft.Xrm.Sdk.Workflow, Version=9.0.0.0, Culture=neutral, PublicKeyToken=31bf3856ad364e35"
            xmlns:s="clr-namespace:System;assembly=mscorlib, Version=4.0.0.0, Culture=neutral, PublicKeyToken=b77a5c561934e089"
            xmlns:scg="clr-namespace:System.Collections.Generic;assembly=mscorlib, Version=4.0.0.0, Culture=neutral, PublicKeyToken=b77a5c561934e089"
            xmlns:sco="clr-namespace:System.Collections.ObjectModel;assembly=mscorlib, Version=4.0.0.0, Culture=neutral, PublicKeyToken=b77a5c561934e089"
            xmlns:this="clr-namespace:" xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
          <x:Members>
            <x:Property Name="InputEntities" Type="InArgument(scg:IDictionary(x:String, mxs:Entity))" />
            <x:Property Name="CreatedEntities" Type="InArgument(scg:IDictionary(x:String, mxs:Entity))" />
          </x:Members>
          <this:XrmWorkflow1a2b3c4d5e6f47a8b9c0d1e2f3a4b5c6.InputEntities>
            <InArgument x:TypeArguments="scg:IDictionary(x:String, mxs:Entity)" />
          </this:XrmWorkflow1a2b3c4d5e6f47a8b9c0d1e2f3a4b5c6.InputEntities>
          <mva:VisualBasic.Settings>Assembly references and imported namespaces for internal implementation</mva:VisualBasic.Settings>
          <mxswa:Workflow>
            {Reference("ConditionSequence", "ConditionStep1: Check credit", """<InArgument x:TypeArguments="x:Boolean" x:Key="Wait">False</InArgument>""", $"""
              <sco:Collection x:TypeArguments="Variable" x:Key="Variables">
                <Variable x:TypeArguments="x:Boolean" Default="False" Name="ConditionBranchStep2_condition" />
                <Variable x:TypeArguments="x:Object" Name="ConditionBranchStep2_1" />
              </sco:Collection>
              <sco:Collection x:TypeArguments="Activity" x:Key="Activities">
                {Get("creditlimit", "ConditionBranchStep2_1")}
                {Evaluate("NotNull", "ConditionBranchStep2_1", null, "ConditionBranchStep2_2")}
                {Get("accountcategorycode", "ConditionBranchStep2_3")}
                {Literal("ConditionBranchStep2_4", "OptionSetValue", "1")}
                {Evaluate("Equal", "ConditionBranchStep2_3", "ConditionBranchStep2_4", "ConditionBranchStep2_5")}
                {Reference("EvaluateLogicalCondition", "EvaluateLogicalCondition", """
                    <InArgument x:TypeArguments="mxsq:LogicalOperator" x:Key="LogicalOperator">And</InArgument>
                    <InArgument x:TypeArguments="x:Boolean" x:Key="LeftOperand">[ConditionBranchStep2_2]</InArgument>
                    <InArgument x:TypeArguments="x:Boolean" x:Key="RightOperand">[ConditionBranchStep2_5]</InArgument>
                    <OutArgument x:TypeArguments="x:Boolean" x:Key="Result">[ConditionBranchStep2_condition]</OutArgument>
                    """)}
                {Branch("ConditionBranchStep2", "[ConditionBranchStep2_condition]", $"""
                    <mcwb:SetFieldRequiredLevel DisplayName="SetFieldRequiredLevelStep1" ControlId="creditonhold" ControlType="standard" {Entity} RequiredLevel="Required" />
                    <mcwb:SetDisplayMode DisplayName="SetDisplayModeStep1" ControlId="name" ControlType="standard" {Entity} IsReadOnly="True" />
                    {Literal("SetAttributeValueStep1_1", "String", "000")}
                    <mxswa:SetEntityProperty Attribute="telephone1" {Entity} Value="[SetAttributeValueStep1_1]">
                      <mxswa:SetEntityProperty.TargetType>
                        <InArgument x:TypeArguments="s:Type"><mxswa:ReferenceLiteral x:TypeArguments="s:Type" Value="x:String" /></InArgument>
                      </mxswa:SetEntityProperty.TargetType>
                    </mxswa:SetEntityProperty>
                    <mcwb:SetAttributeValue DisplayName="SetAttributeValueStep1" {Entity} />
                    {Literal("SetMessageStep1_1", "String", "Credit limit is too high")}
                    <mcwb:SetMessage DisplayName="SetMessageStep1" ControlId="creditlimit" ControlType="standard" {Entity} />
                    """)}
                {Get("creditlimit", "ConditionBranchStep3_1")}
                {Evaluate("Null", "ConditionBranchStep3_1", null, "ConditionBranchStep3_condition")}
                {Branch("ConditionBranchStep3", "[ConditionBranchStep3_condition]", $"""
                    <mcwb:SetVisibility DisplayName="SetVisibilityStep1" ControlId="fax" ControlType="standard" {Entity} IsVisible="False" />
                    """)}
                {Branch("ConditionBranchStep4", "True", $"""
                    <mcwb:SetDisplayMode DisplayName="SetDisplayModeStep2" ControlId="name" ControlType="standard" {Entity} IsReadOnly="False" />
                    {Literal("SetAttributeValueStep2_1", "OptionSetValue", "2")}
                    <mxswa:SetEntityProperty Attribute="accountcategorycode" {Entity} Value="[SetAttributeValueStep2_1]" />
                    <mcwb:SetDefaultValue DisplayName="SetDefaultValueStep1" {Entity} />
                    <mcwb:SetFieldRequiredLevel DisplayName="SetFieldRequiredLevelStep2" ControlId="websiteurl" ControlType="standard" {Entity} RequiredLevel="Recommended" />
                    <mcwb:SetFieldRequiredLevel DisplayName="SetFieldRequiredLevelStep3" ControlId="fax" ControlType="standard" {Entity} RequiredLevel="None" />
                    """)}
              </sco:Collection>
              """)}
          </mxswa:Workflow>
        </Activity>
        """;

    [Fact]
    public void A_rule_reads_as_its_conditions_and_actions()
    {
        var steps = BusinessRuleReader.Read(Sample);

        Assert.Equal(
        [
            "If creditlimit contains data AND accountcategorycode equals 1",
            "    Make creditonhold required",
            "    Lock name",
            "    Set telephone1 value to 000",
            "    Show error message on creditlimit: \"Credit limit is too high\"",
            "Else if creditlimit does not contain data",
            "    Hide fax",
            "Else",
            "    Unlock name",
            "    Set default value of accountcategorycode to 2",
            "    Make websiteurl recommended",
            "    Make fax not required"
        ], steps.Select(s => s.Indented));
        Assert.Equal([BusinessRuleReader.If, BusinessRuleReader.ElseIf, BusinessRuleReader.Else],
            steps.Where(s => s.Depth == 0).Select(s => s.Kind));
        Assert.All(steps.Where(s => s.Depth == 1), s => Assert.Equal(BusinessRuleReader.Action, s.Kind));
    }

    [Fact]
    public void An_unconditional_rule_and_an_unknown_named_step_are_read()
    {
        var xaml = $"""
            <Activity xmlns="http://schemas.microsoft.com/netfx/2009/xaml/activities" xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
                xmlns:a="clr-namespace:Microsoft.Crm.Workflow.BusinessEntities;assembly={Crm}" xmlns:b="clr-namespace:Microsoft.Xrm.Sdk.Workflow.Activities;assembly=Microsoft.Xrm.Sdk.Workflow" xmlns:sco="clr-namespace:System.Collections.ObjectModel;assembly=mscorlib">
              <b:Workflow>
                <Persist />
                <a:SetVisibility ControlId="name" ControlType="standard" IsVisible="True" />
                <a:SomethingNew DisplayName="Do something new" />
                {Reference("ConditionBranch", "ConditionBranchStep1", """<InArgument x:TypeArguments="x:Boolean" x:Key="Condition">[unknown]</InArgument>""",
                    Then("ConditionBranchStep1", """<a:SetDisplayMode ControlId="name" IsReadOnly="[True]" />"""))
                    .Replace("mxswa:", "b:")}
              </b:Workflow>
            </Activity>
            """;

        Assert.Equal(
        [
            new BusinessRuleStep(0, BusinessRuleReader.Action, "Show name"),
            new BusinessRuleStep(0, BusinessRuleReader.Other, "Do something new"),
            new BusinessRuleStep(0, BusinessRuleReader.If, "If (condition)"),
            new BusinessRuleStep(1, BusinessRuleReader.Action, "Lock name")
        ], BusinessRuleReader.Read(xaml));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("<Activity><unclosed")]
    [InlineData("not xml at all")]
    [InlineData("<Activity xmlns=\"http://schemas.microsoft.com/netfx/2009/xaml/activities\"><Sequence><Assign /></Sequence></Activity>")]
    public void Unreadable_or_empty_xaml_gives_no_steps(string? xaml)
    {
        Assert.Empty(BusinessRuleReader.Read(xaml));
    }

    // ---------------------------------------------------------------- the less usual shapes

    /// <summary>A rule whose workflow holds <paramref name="body"/>, with the prefixes the helpers use.</summary>
    private static string Rule(string body) => $"""
        <Activity xmlns="http://schemas.microsoft.com/netfx/2009/xaml/activities" xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
            xmlns:mcwb="clr-namespace:Microsoft.Crm.Workflow.BusinessEntities;assembly={Crm}"
            xmlns:mxsq="clr-namespace:Microsoft.Xrm.Sdk.Query;assembly=Microsoft.Xrm.Sdk"
            xmlns:mxswa="clr-namespace:Microsoft.Xrm.Sdk.Workflow.Activities;assembly=Microsoft.Xrm.Sdk.Workflow"
            xmlns:s="clr-namespace:System;assembly=mscorlib" xmlns:sco="clr-namespace:System.Collections.ObjectModel;assembly=mscorlib">
          <mxswa:Workflow>
            {body}
          </mxswa:Workflow>
        </Activity>
        """;

    private static IEnumerable<string> Lines(string body) => BusinessRuleReader.Read(Rule(body)).Select(s => s.Indented);

    /// <summary>A Composite held under <paramref name="key"/> (Then, Else) of a ConditionBranch.</summary>
    private static string Composite(string key, string activities) =>
        Reference("Composite", key, "", $"""<sco:Collection x:TypeArguments="Activity" x:Key="Activities">{activities}</sco:Collection>""",
            key: $"x:Key=\"{key}\" ");

    /// <summary>A ConditionBranch with whatever Then and Else properties it is given.</summary>
    private static string BranchWith(string condition, string properties) =>
        Reference("ConditionBranch", "ConditionBranchStep",
            $"""<InArgument x:TypeArguments="x:Boolean" x:Key="Condition">{condition}</InArgument>""", properties);

    private static string Sequence(string activities) =>
        Reference("ConditionSequence", "ConditionStep", "",
            $"""<sco:Collection x:TypeArguments="Activity" x:Key="Activities">{activities}</sco:Collection>""");

    [Theory]
    [InlineData("""<mcwb:SetDisplayMode />""", "Unlock a field")]
    [InlineData("""<mcwb:SetDisplayMode ControlId="" Attribute="name" IsReadOnly="true" />""", "Lock name")]
    [InlineData("""<mcwb:SetDisplayMode ControlId="" Attribute="" IsReadOnly="False" />""", "Unlock a field")]
    [InlineData("""<mcwb:SetVisibility Attribute="fax" />""", "Hide fax")]
    [InlineData("""<mcwb:SetVisibility IsVisible="[True]" />""", "Show a field")]
    [InlineData("""<mcwb:SetFieldRequiredLevel ControlId="name" RequiredLevel="ApplicationRequired" />""", "Make name required")]
    [InlineData("""<mcwb:SetFieldRequiredLevel ControlId="name" RequiredLevel="SystemRequired" />""", "Make name required")]
    [InlineData("""<mcwb:SetFieldRequiredLevel ControlId="name" RequiredLevel=" none " />""", "Make name not required")]
    [InlineData("""<mcwb:SetFieldRequiredLevel ControlId="name" RequiredLevel="BusinessCritical" />""", "Make name BusinessCritical")]
    [InlineData("""<mcwb:SetFieldRequiredLevel />""", "Make a field required")]
    [InlineData("""
        <mcwb:SetFieldRequiredLevel ControlId="name">
          <mcwb:SetFieldRequiredLevel.Arguments>
            <InArgument x:Key="ControlType">standard</InArgument>
            <InArgument x:Key="RequiredLevel"> Recommended </InArgument>
          </mcwb:SetFieldRequiredLevel.Arguments>
        </mcwb:SetFieldRequiredLevel>
        """, "Make name recommended")]
    [InlineData("""<mcwb:SetMessage />""", "Show error message on a field")]
    [InlineData("""<mcwb:SetMessage ControlId="name" ControlType="standard" DisplayName="SetMessageStep1" Text="&quot;Too &quot;&quot;big&quot;&quot;&quot;" />""",
        "Show error message on name: \"Too \"big\"\"")]
    [InlineData("""
        <mcwb:SetMessage Attribute="name">
          <mcwb:SetMessage.Text><InArgument x:TypeArguments="x:String">"Hello"</InArgument></mcwb:SetMessage.Text>
        </mcwb:SetMessage>
        """, "Show error message on name: \"Hello\"")]
    public void An_action_reads_with_what_it_names_or_a_field(string action, string expected)
    {
        Assert.Equal([new BusinessRuleStep(0, BusinessRuleReader.Action, expected)], BusinessRuleReader.Read(Rule(action)));
    }

    [Fact]
    public void A_message_is_the_literal_it_refers_to_or_the_one_computed_just_before_it()
    {
        Assert.Equal(
        [
            "Show error message on name: \"Referred to\"",
            "Show error message on fax: \"Past the plumbing\"",
            "Show error message on phone",
            "Show error message on web",
            "Hide web",
            "Show error message on email"
        ], Lines($"""
            {Literal("msg1", "String", "Referred to")}
            <mcwb:SetMessage ControlId="name" Text="[msg1]" />
            {Literal("msg2", "String", "Past the plumbing")}
            <Assign />
            {Get("creditlimit", "got1")}
            {Evaluate("NotNull", "got1", null, "cond1")}
            <mcwb:SetMessage ControlId="fax" />
            {Reference("EvaluateExpression", "EvaluateExpression", """<OutArgument x:Key="Result">[notALiteral]</OutArgument>""")}
            <mcwb:SetMessage ControlId="phone" />
            {Reference("EvaluateExpression", "EvaluateExpression", """<InArgument x:Key="Parameters">"no result"</InArgument>""")}
            <mcwb:SetMessage ControlId="web" />
            <mcwb:SetVisibility ControlId="web" />
            <mcwb:SetMessage ControlId="email" />
            """));
    }

    [Fact]
    public void A_recommendation_reads_with_its_field_title_and_what_it_does()
    {
        Assert.Equal(
        [
            new BusinessRuleStep(0, BusinessRuleReader.Action, "Recommendation on fax: Fill in the fax"),
            new BusinessRuleStep(1, BusinessRuleReader.Action, "Show fax"),
            new BusinessRuleStep(0, BusinessRuleReader.Action, "Recommendation on name"),
            new BusinessRuleStep(0, BusinessRuleReader.Action, "Recommendation on a field")
        ], BusinessRuleReader.Read(Rule("""
            <mcwb:Recommendation DisplayName="RecommendationStep1" ControlId="fax" Title="Fill in the fax">
              <mcwb:Recommendation.Properties>
                <sco:Collection x:TypeArguments="Activity" x:Key="Activities">
                  <mcwb:SetVisibility ControlId="fax" IsVisible="True" />
                </sco:Collection>
              </mcwb:Recommendation.Properties>
            </mcwb:Recommendation>
            <mcwb:Recommendation Attribute="name" Title="" />
            <mcwb:Recommendation />
            """)));
    }

    [Fact]
    public void A_set_value_step_with_no_field_reads_even_as_the_first_step()
    {
        Assert.Equal(["Set a field value"], Lines("""<mcwb:SetAttributeValue />"""));
    }

    [Fact]
    public void Set_value_steps_read_with_what_they_set_and_fold_into_a_default()
    {
        Assert.Equal(
        [
            "Set default value of name",
            "Set a field value",
            "Set telephone1 value",
            "Set fax value",
            "Set fax value",
            "Set fax value to creditlimit",
            "Hide fax",
            "Set default value of a field",
            "Set a field value",
            "If (condition)",
            "    Set name value to creditlimit",
            "Set default value of a field"
        ], Lines($"""
            <mcwb:SetDefaultValue ControlId="name" />
            <mxswa:SetEntityProperty Value="[unknownValue]" />
            <mcwb:SetAttributeValue />
            <mxswa:SetEntityProperty Attribute="telephone1" />
            <mcwb:SetAttributeValue ControlId="fax" />
            <mcwb:SetAttributeValue ControlId="fax" />
            {Get("creditlimit", "got1")}
            <mxswa:SetEntityProperty Attribute="fax" Value="[got1]" />
            <mcwb:SetAttributeValue Attribute="fax" />
            <mcwb:SetVisibility ControlId="fax" />
            <mcwb:SetDefaultValue />
            <mcwb:SetAttributeValue />
            {BranchWith("[True]", Composite("Then", """<mxswa:SetEntityProperty Attribute="name" Value="got1" />"""))}
            <mcwb:SetDefaultValue />
            """));
    }

    [Fact]
    public void Values_are_read_from_fields_literals_and_expressions_that_refer_to_them()
    {
        Assert.Equal(
        [
            "Set a value to creditlimit",
            "Set b value to creditlimit",
            "Set c value to Contoso",
            "Set d value",
            "Set d value",
            "Set e value",
            "Set f value",
            "Set g value",
            "Set h value",
            "Set i value"
        ], Lines($"""
            {Get("creditlimit", "got1")}
            <mxswa:GetEntityProperty Attribute="" Value="[got2]" />
            <mxswa:GetEntityProperty Attribute="name" />
            <mxswa:GetEntityProperty Value="[got3]" />
            <mxswa:GetEntityProperty Attribute="name" Value="[not a variable]" />
            {Reference("EvaluateExpression", "EvaluateExpression", """
                <InArgument x:Key="Parameters">[New Object() { got1 }]</InArgument>
                <OutArgument x:Key="Result">[expr1]</OutArgument>
                """)}
            {Literal("lit1", "String", "Contoso")}
            {Reference("EvaluateExpression", "EvaluateExpression", """
                <InArgument x:Key="Parameters">[New Object() { lit1 }]</InArgument>
                <OutArgument x:Key="Result">[expr2]</OutArgument>
                """)}
            {Reference("EvaluateExpression", "EvaluateExpression", """
                <InArgument x:Key="Parameters">[New Object() { nothingKnown }]</InArgument>
                <OutArgument x:Key="Result">[expr3]</OutArgument>
                """)}
            {Reference("EvaluateExpression", "EvaluateExpression", """<OutArgument x:Key="Result">[expr4]</OutArgument>""")}
            <mxswa:SetEntityProperty Attribute="a" Value="[got1]" />
            <mxswa:SetEntityProperty Attribute="b" Value="[expr1]" />
            <mxswa:SetEntityProperty Attribute="c" Value="[expr2]" />
            <mxswa:SetEntityProperty Attribute="d" Value="[got2]" />
            <mxswa:SetEntityProperty Attribute="d" Value="[got3]" />
            <mxswa:SetEntityProperty Attribute="e" Value="[expr3]" />
            <mxswa:SetEntityProperty Attribute="f" Value="[expr4]" />
            <mxswa:SetEntityProperty Attribute="g" Value="[got1" />
            <mxswa:SetEntityProperty Attribute="h" Value="[]" />
            <mxswa:SetEntityProperty Attribute="i" Value="" />
            """));
    }

    [Theory]
    [InlineData("Equal", "equals")]
    [InlineData("NotEqual", "does not equal")]
    [InlineData("GreaterThan", "is greater than")]
    [InlineData("GreaterEqual", "is greater than or equal to")]
    [InlineData("LessThan", "is less than")]
    [InlineData("LessEqual", "is less than or equal to")]
    [InlineData("Null", "does not contain data")]
    [InlineData("NotNull", "contains data")]
    [InlineData("Like", "contains")]
    [InlineData("Contains", "contains")]
    [InlineData("NotLike", "does not contain")]
    [InlineData("DoesNotContain", "does not contain")]
    [InlineData("BeginsWith", "begins with")]
    [InlineData("DoesNotBeginWith", "does not begin with")]
    [InlineData("EndsWith", "ends with")]
    [InlineData("DoesNotEndWith", "does not end with")]
    [InlineData("In", "is one of")]
    [InlineData("NotIn", "is not one of")]
    [InlineData("", "matches")]
    [InlineData("OnOrAfter", "on or after")]
    [InlineData("[Microsoft.Xrm.Sdk.Query.ConditionOperator.LastXDays]", "last x days")]
    public void A_condition_operator_reads_as_words(string op, string phrase)
    {
        var steps = BusinessRuleReader.Read(Rule($"""
            {Get("name", "got1")}
            {Evaluate(op, "got1", null, "cond1")}
            {BranchWith("[cond1]", "")}
            """));

        Assert.Equal([new BusinessRuleStep(0, BusinessRuleReader.If, "If name " + phrase)], steps);
    }

    [Fact]
    public void Conditions_read_with_their_values_and_join_with_and_or_or()
    {
        Assert.Equal(
        [
            "If name begins with Con \"Ltd\"",
            "If (value) matches",
            "If (value) equals creditlimit and Contoso",
            "If (condition) OR name begins with Con \"Ltd\"",
            "If name begins with Con \"Ltd\" AND (value) matches",
            "If (condition) AND (condition)",
            "If (condition)",
            "If (condition)",
            "If (condition)"
        ], Lines($"""
            {Get("name", "got1")}
            {Get("creditlimit", "got2")}
            {Literal("lit1", "String", "Contoso")}
            {Evaluate("[ConditionOperator.BeginsWith]", "got1", "\"Con \"\"Ltd\"\"\"", "cond1")}
            {Reference("EvaluateCondition", "EvaluateCondition", """<OutArgument x:Key="Result">[cond2]</OutArgument>""")}
            {Evaluate("Equal", "[got1 + 1]", "got2, lit1, unknownName", "cond3")}
            {Reference("EvaluateCondition", "EvaluateCondition", """<InArgument x:Key="ConditionOperator">Equal</InArgument>""")}
            {Reference("EvaluateLogicalCondition", "EvaluateLogicalCondition", """
                <InArgument x:Key="LogicalOperator">[LogicalOperator.Or]</InArgument>
                <InArgument x:Key="LeftOperand">[unknownCondition]</InArgument>
                <InArgument x:Key="RightOperand">[cond1]</InArgument>
                <OutArgument x:Key="Result">[or1]</OutArgument>
                """)}
            {Reference("EvaluateLogicalCondition", "EvaluateLogicalCondition", """
                <InArgument x:Key="LeftOperand">[cond1]</InArgument>
                <InArgument x:Key="RightOperand">[cond2]</InArgument>
                <OutArgument x:Key="Result">[and1]</OutArgument>
                """)}
            {Reference("EvaluateLogicalCondition", "EvaluateLogicalCondition", """<OutArgument x:Key="Result">[neither]</OutArgument>""")}
            {Reference("EvaluateLogicalCondition", "EvaluateLogicalCondition", """<InArgument x:Key="LeftOperand">[cond1]</InArgument>""")}
            {BranchWith("[cond1]", "")}
            {BranchWith("[cond2]", "")}
            {BranchWith("[cond3]", "")}
            {BranchWith("[or1]", "")}
            {BranchWith("[and1]", "")}
            {BranchWith("[neither]", "")}
            {BranchWith("[cond1 And cond2]", "")}
            {BranchWith("cond1]", "")}
            {Reference("ConditionBranch", "ConditionBranchStep", """<x:Null x:Key="Condition" />""")}
            """));
    }

    [Fact]
    public void A_condition_can_be_given_as_an_attribute_rather_than_an_argument()
    {
        Assert.Equal(["If creditlimit contains data", "    Show fax"], Lines($"""
            {Get("creditlimit", "got1")}
            {Evaluate("NotNull", "got1", null, "cond1")}
            <mxswa:ActivityReference AssemblyQualifiedName="Microsoft.Crm.Workflow.Activities.ConditionBranch, {Crm}" Condition="[cond1]">
              <mxswa:ActivityReference.Arguments><InArgument x:Key="Description">Check</InArgument></mxswa:ActivityReference.Arguments>
              <mxswa:ActivityReference.Properties>
                <mcwb:SetVisibility x:Key="Then" ControlId="fax" IsVisible="True" />
              </mxswa:ActivityReference.Properties>
            </mxswa:ActivityReference>
            """));
    }

    [Fact]
    public void A_sequence_with_an_unconditional_later_branch_reads_it_as_else_and_a_branch_may_have_no_then()
    {
        Assert.Equal(
        [
            "If (condition)",
            "Else",
            "    Show fax",
            "Else"
        ], Lines(Sequence($"""
            {BranchWith("[unknown]", """<x:Null x:Key="Then" /><x:Null x:Key="Else" />""")}
            {Reference("ConditionBranch", "ConditionBranchStep", """<x:Null x:Key="Condition" />""",
                Composite("Then", """<mcwb:SetVisibility ControlId="fax" IsVisible="True" />"""))}
            {BranchWith(" [ true ] ", Composite("Then", ""))}
            """)));
    }

    [Fact]
    public void A_branch_with_its_own_else_reads_it_after_its_actions()
    {
        Assert.Equal(
        [
            "If (condition)",
            "    Lock name",
            "Else",
            "    Unlock name",
            "    Hide fax",
            "If (condition)",
            "Else",
            "    Show phone",
            "If (condition)",
            "Else",
            "    Custom step",
            "If (condition)",
            "If (condition)"
        ], Lines($"""
            {BranchWith("[a]", Composite("Then", """<mcwb:SetDisplayMode ControlId="name" IsReadOnly="True" />""")
                + Composite("Else", """<mcwb:SetDisplayMode ControlId="name" /><mcwb:SetVisibility ControlId="fax" />"""))}
            {BranchWith("[b]", """<mcwb:SetVisibility x:Key="Else" ControlId="phone" IsVisible="True" />""")}
            {BranchWith("[c]", Composite("Else", Reference("CustomStep", "Custom step", "")))}
            {BranchWith("[d]", Composite("Else", "<Assign /><Persist />"))}
            {BranchWith("[e]", Composite("Else", ""))}
            """));
    }

    [Fact]
    public void An_else_holding_just_another_condition_reads_as_else_if()
    {
        Assert.Equal(
        [
            "If (condition)",
            "Else if creditlimit contains data",
            "    Show fax",
            "If (condition)",
            "Else if creditlimit contains data",
            "    Hide fax",
            "Else if (condition)",
            "Else",
            "    Lock name"
        ], Lines($"""
            {Get("creditlimit", "got1")}
            {Evaluate("NotNull", "got1", null, "cond1")}
            {BranchWith("[a]", Composite("Else",
                BranchWith("[cond1]", Composite("Then", """<mcwb:SetVisibility ControlId="fax" IsVisible="True" />"""))))}
            {BranchWith("[b]", Composite("Else", Sequence($"""
                {BranchWith("[cond1]", Composite("Then", """<mcwb:SetVisibility ControlId="fax" />"""))}
                <Assign />
                {BranchWith("[unknown]", "")}
                {BranchWith("True", Composite("Then", """<mcwb:SetDisplayMode ControlId="name" IsReadOnly="True" />"""))}
                """)))}
            """));
    }

    [Fact]
    public void Activity_references_are_walked_named_or_left_out_by_their_type()
    {
        Assert.Equal(
        [
            new BusinessRuleStep(0, BusinessRuleReader.Action, "Show fax"),
            new BusinessRuleStep(0, BusinessRuleReader.Other, "Untyped step"),
            new BusinessRuleStep(0, BusinessRuleReader.Other, "My step")
        ], BusinessRuleReader.Read(Rule($"""
            {Reference("Composite", "Composite", "",
                """<sco:Collection x:TypeArguments="Activity" x:Key="Activities"><mcwb:SetVisibility ControlId="fax" IsVisible="True" /></sco:Collection>""")}
            {Reference("Composite", "Composite", "")}
            {Reference("EvaluateLogicalCondition", "EvaluateLogicalCondition", "")}
            <mxswa:ActivityReference DisplayName="Untyped step" />
            <mxswa:ActivityReference />
            <mxswa:ActivityReference AssemblyQualifiedName="MyStep, MyAssembly" DisplayName="My step" />
            <mxswa:ActivityReference AssemblyQualifiedName="Custom.Unnamed, MyAssembly" />
            """)));
    }

    [Theory]
    [InlineData("Activity")]
    [InlineData("Workflow")]
    [InlineData("Sequence")]
    [InlineData("Collection")]
    [InlineData("Flowchart")]
    public void A_named_container_is_walked_rather_than_read_as_a_step(string container)
    {
        Assert.Equal([new BusinessRuleStep(0, BusinessRuleReader.Action, "Show fax")], BusinessRuleReader.Read(Rule($"""
            <{container} DisplayName="Named {container}">
              <mcwb:SetVisibility ControlId="fax" IsVisible="True" />
              <mcwb:Unknown DisplayName="" />
            </{container}>
            """)));
    }
}
