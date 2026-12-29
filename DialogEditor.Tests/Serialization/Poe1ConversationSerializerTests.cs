using System.Xml.Linq;
using DialogEditor.Core.Editing;
using DialogEditor.Core.Models;
using DialogEditor.Core.Parsing;
using DialogEditor.Core.Serialization;

namespace DialogEditor.Tests.Serialization;

public class Poe1ConversationSerializerTests
{
    private const string TwoNodeXml = """
        <FlowChartFile xmlns:xsi="http://www.w3.org/2001/XMLSchema-instance">
          <Nodes>
            <FlowChartNode xsi:type="TalkNode">
              <NodeID>0</NodeID>
              <SpeakerGuid>aaaa</SpeakerGuid><ListenerGuid>bbbb</ListenerGuid>
              <Links>
                <FlowChartLink>
                  <FromNodeID>0</FromNodeID><ToNodeID>1</ToNodeID>
                  <RandomWeight>1</RandomWeight>
                  <QuestionNodeTextDisplay>ShowOnce</QuestionNodeTextDisplay>
                  <Conditionals><Components/></Conditionals>
                </FlowChartLink>
              </Links>
              <Conditionals><Components>
                <ExpressionComponent><Data><FullName>SomeCond</FullName><Parameters/></Data></ExpressionComponent>
              </Components></Conditionals>
              <OnEnterScripts/><OnExitScripts/><OnUpdateScripts/>
              <DisplayType>Conversation</DisplayType><Persistence>None</Persistence>
              <ActorDirection/><Comments/><VOFilename/>
            </FlowChartNode>
            <FlowChartNode xsi:type="TalkNode">
              <NodeID>1</NodeID>
              <SpeakerGuid>cccc</SpeakerGuid><ListenerGuid>dddd</ListenerGuid>
              <Links/>
              <Conditionals><Components/></Conditionals>
              <OnEnterScripts/><OnExitScripts/><OnUpdateScripts/>
              <DisplayType>Conversation</DisplayType><Persistence>None</Persistence>
              <ActorDirection/><Comments/><VOFilename/>
            </FlowChartNode>
          </Nodes>
        </FlowChartFile>
        """;

    private static NodeEditSnapshot Node(int id, string speaker = "aaaa",
        IReadOnlyList<LinkEditSnapshot>? links = null) =>
        new(id, false, SpeakerCategory.Npc, speaker, "bbbb",
            "text", "", "Conversation", "None", "", "", "", false, false,
            links ?? [], [], []);

    [Fact]
    public void Serialize_UpdatesSpeakerGuid()
    {
        var snapshot = new ConversationEditSnapshot([Node(0, "new-guid"), Node(1)]);
        var result   = Poe1ConversationSerializer.Serialize(TwoNodeXml, snapshot);
        var nodes    = Poe1ConversationParser.ParseXml(result);
        Assert.Equal("new-guid", nodes[0].SpeakerGuid);
    }

    [Fact]
    public void Serialize_RoundTripsConditions()
    {
        // Parse the XML to get structured conditions, include them in snapshot,
        // serialize back, parse again — conditions must survive the round-trip.
        var parsedNodes = Poe1ConversationParser.ParseXml(TwoNodeXml);
        var snap0 = Node(0) with { Conditions = parsedNodes[0].Conditions };
        var snapshot = new ConversationEditSnapshot([snap0, Node(1)]);
        var result   = Poe1ConversationSerializer.Serialize(TwoNodeXml, snapshot);
        var doc      = XDocument.Parse(result);
        var conds    = doc.Descendants("FlowChartNode").First()
                          .Element("Conditionals")!.Element("Components")!
                          .Elements("ExpressionComponent");
        Assert.NotEmpty(conds);
    }

    [Fact]
    public void Serialize_AddsNewNode_KeepsItsOutgoingLinks()
    {
        // Regression (B-005): a node added by the editor (absent from the original
        // XML) must be written with its outgoing links, or it is a dead end in-game.
        var links    = new[] { new LinkEditSnapshot(99, 1, 1, "ShowOnce", false) };
        var snapshot = new ConversationEditSnapshot([Node(0), Node(1), Node(99, links: links)]);

        var result = Poe1ConversationSerializer.Serialize(TwoNodeXml, snapshot);

        var nodes = Poe1ConversationParser.ParseXml(result);
        var added = nodes.Single(n => n.NodeId == 99);
        var link  = Assert.Single(added.Links);
        Assert.Equal(1, link.ToNodeId);
    }

    [Fact]
    public void Serialize_DeletesRemovedNode()
    {
        var snapshot = new ConversationEditSnapshot([Node(0)]);
        var result   = Poe1ConversationSerializer.Serialize(TwoNodeXml, snapshot);
        var nodes    = Poe1ConversationParser.ParseXml(result);
        Assert.DoesNotContain(nodes, n => n.NodeId == 1);
    }

    [Fact]
    public void Serialize_AddsNewNode()
    {
        var snapshot = new ConversationEditSnapshot([Node(0), Node(1), Node(99)]);
        var result   = Poe1ConversationSerializer.Serialize(TwoNodeXml, snapshot);
        var nodes    = Poe1ConversationParser.ParseXml(result);
        Assert.Contains(nodes, n => n.NodeId == 99);
    }

    private static NodeEditSnapshot ScriptNode(int id) =>
        new(id, false, SpeakerCategory.Script, "aaaa", "bbbb",
            "text", "", "Conversation", "None", "", "", "", false, false,
            [], [], []);

    private static NodeEditSnapshot NarratorNode(int id) =>
        new(id, false, SpeakerCategory.Narrator, "00000000-0000-0000-0000-000000000000", "bbbb",
            "text", "", "Conversation", "None", "", "", "", false, false,
            [], [], []);

    [Fact]
    public void Serialize_ScriptNode_EmitsScriptNodeXsiType()
    {
        var snapshot = new ConversationEditSnapshot([ScriptNode(0), Node(1)]);
        var result   = Poe1ConversationSerializer.Serialize(TwoNodeXml, snapshot);
        var doc      = System.Xml.Linq.XDocument.Parse(result);
        var ns       = System.Xml.Linq.XNamespace.Get("http://www.w3.org/2001/XMLSchema-instance");
        var node0    = doc.Descendants("FlowChartNode").First(n => (int)n.Element("NodeID")! == 0);
        Assert.Equal("ScriptNode", node0.Attribute(ns + "type")?.Value);
    }

    [Fact]
    public void Serialize_NarratorNode_EmitsTalkNodeXsiType()
    {
        var snapshot = new ConversationEditSnapshot([NarratorNode(0), Node(1)]);
        var result   = Poe1ConversationSerializer.Serialize(TwoNodeXml, snapshot);
        var doc      = System.Xml.Linq.XDocument.Parse(result);
        var ns       = System.Xml.Linq.XNamespace.Get("http://www.w3.org/2001/XMLSchema-instance");
        var node0    = doc.Descendants("FlowChartNode").First(n => (int)n.Element("NodeID")! == 0);
        Assert.Equal("TalkNode", node0.Attribute(ns + "type")?.Value);
    }

    [Fact]
    public void Serialize_NewScriptNode_EmitsScriptNodeXsiType()
    {
        var snapshot = new ConversationEditSnapshot([Node(0), Node(1), ScriptNode(99)]);
        var result   = Poe1ConversationSerializer.Serialize(TwoNodeXml, snapshot);
        var doc      = System.Xml.Linq.XDocument.Parse(result);
        var ns       = System.Xml.Linq.XNamespace.Get("http://www.w3.org/2001/XMLSchema-instance");
        var node99   = doc.Descendants("FlowChartNode").First(n => (int)n.Element("NodeID")! == 99);
        Assert.Equal("ScriptNode", node99.Attribute(ns + "type")?.Value);
    }

    // ── #111: saved files must deserialize with the game's own model ─────────────
    // In OEIFormats, ScriptCall is a plain class; ConditionalCall derives from
    // ExpressionComponent. XmlSerializer rejects <ScriptCall xsi:type="ConditionalCall">
    // ("The specified type was not recognized"), so the game cannot load the file.

    private static readonly XNamespace XsiNs = "http://www.w3.org/2001/XMLSchema-instance";

    private static NodeEditSnapshot WithScript(NodeEditSnapshot n, ScriptCategory category) =>
        n with { Scripts = [new ScriptCall("Void SetGlobal(String, Int32)", ["g_x", "1"], category)] };

    [Theory]
    [InlineData(ScriptCategory.Enter)]
    [InlineData(ScriptCategory.Exit)]
    [InlineData(ScriptCategory.Update)]
    public void Serialize_ExistingNode_ScriptCallsCarryNoXsiType(ScriptCategory category)
    {
        var snapshot = new ConversationEditSnapshot([WithScript(Node(0), category), Node(1)]);
        var doc      = XDocument.Parse(Poe1ConversationSerializer.Serialize(TwoNodeXml, snapshot));

        var calls = doc.Descendants("ScriptCall").ToList();
        Assert.Single(calls);
        Assert.Null(calls[0].Attribute(XsiNs + "type"));
    }

    [Fact]
    public void Serialize_NewNode_ScriptCallsCarryNoXsiType()
    {
        var snapshot = new ConversationEditSnapshot(
            [Node(0), Node(1), WithScript(Node(99), ScriptCategory.Enter)]);
        var doc = XDocument.Parse(Poe1ConversationSerializer.Serialize(TwoNodeXml, snapshot));

        var calls = doc.Descendants("ScriptCall").ToList();
        Assert.Single(calls);
        Assert.Null(calls[0].Attribute(XsiNs + "type"));
    }

    [Fact]
    public void Serialize_ScriptCalls_StillRoundTrip()
    {
        var snapshot = new ConversationEditSnapshot([WithScript(Node(0), ScriptCategory.Exit), Node(1)]);
        var nodes    = Poe1ConversationParser.ParseXml(
            Poe1ConversationSerializer.Serialize(TwoNodeXml, snapshot));

        var script = Assert.Single(nodes.First(n => n.NodeId == 0).Scripts);
        Assert.Equal("Void SetGlobal(String, Int32)", script.FullName);
        Assert.Equal(["g_x", "1"], script.Parameters);
        Assert.Equal(ScriptCategory.Exit, script.Category);
    }

    // A node without <DisplayType>/<Persistence> (e.g. a BankNode) parses to "".
    // Writing that back as an empty element is not a valid enum value for the game's
    // XmlSerializer; leaving it out lets the DialogueNode constructor default apply.

    private const string NodeWithoutEnumsXml = """
        <FlowChartFile xmlns:xsi="http://www.w3.org/2001/XMLSchema-instance">
          <Nodes>
            <FlowChartNode xsi:type="BankNode">
              <NodeID>0</NodeID>
              <Links/>
              <Conditionals><Components/></Conditionals>
              <OnEnterScripts/><OnExitScripts/><OnUpdateScripts/>
            </FlowChartNode>
          </Nodes>
        </FlowChartFile>
        """;

    private static NodeEditSnapshot NodeWithoutEnums(int id) =>
        Node(id) with { DisplayType = "", Persistence = "" };

    [Theory]
    [InlineData("DisplayType")]
    [InlineData("Persistence")]
    public void Serialize_ExistingNode_DoesNotAddEmptyEnumElement(string element)
    {
        var snapshot = new ConversationEditSnapshot([NodeWithoutEnums(0)]);
        var doc      = XDocument.Parse(Poe1ConversationSerializer.Serialize(NodeWithoutEnumsXml, snapshot));

        Assert.Empty(doc.Descendants(element));
    }

    [Theory]
    [InlineData("DisplayType")]
    [InlineData("Persistence")]
    public void Serialize_NewNode_DoesNotAddEmptyEnumElement(string element)
    {
        var snapshot = new ConversationEditSnapshot([Node(0), Node(1), NodeWithoutEnums(99)]);
        var doc      = XDocument.Parse(Poe1ConversationSerializer.Serialize(TwoNodeXml, snapshot));

        var node99 = doc.Descendants("FlowChartNode").First(n => (int)n.Element("NodeID")! == 99);
        Assert.Null(node99.Element(element));
    }

    [Theory]
    [InlineData("DisplayType")]
    [InlineData("Persistence")]
    public void Serialize_ExistingNode_RemovesEmptyEnumElementAlreadyPresent(string element)
    {
        // A file an earlier build already broke: <DisplayType/> must not survive a re-save.
        var broken   = TwoNodeXml.Replace("<DisplayType>Conversation</DisplayType><Persistence>None</Persistence>",
                                          "<DisplayType/><Persistence/>");
        var snapshot = new ConversationEditSnapshot([NodeWithoutEnums(0), NodeWithoutEnums(1)]);
        var doc      = XDocument.Parse(Poe1ConversationSerializer.Serialize(broken, snapshot));

        Assert.Empty(doc.Descendants(element));
    }

    // ── #112: links may omit RandomWeight / QuestionNodeTextDisplay ──────────────
    // 13 shipped conversations (e.g. 03_cv_aldwyn) write links with neither element;
    // the game's DialogueLink constructor defaults them to 1 / ShowOnce. The save must
    // not crash, and must add an element only when the value differs from that default.

    private const string LinkWithoutDefaultsXml = """
        <ConversationData xmlns:xsi="http://www.w3.org/2001/XMLSchema-instance">
          <Nodes>
            <FlowChartNode xsi:type="TalkNode">
              <NodeID>0</NodeID>
              <SpeakerGuid>aaaa</SpeakerGuid><ListenerGuid>bbbb</ListenerGuid>
              <Links>
                <FlowChartLink xsi:type="DialogueLink">
                  <FromNodeID>0</FromNodeID><ToNodeID>1</ToNodeID><PointsToGhost>false</PointsToGhost>
                  <Conditionals><Components/></Conditionals><ClassExtender><ExtendedProperties/></ClassExtender>
                </FlowChartLink>
              </Links>
              <Conditionals><Components/></Conditionals>
              <OnEnterScripts/><OnExitScripts/><OnUpdateScripts/>
              <DisplayType>Conversation</DisplayType><Persistence>None</Persistence>
            </FlowChartNode>
            <FlowChartNode xsi:type="TalkNode">
              <NodeID>1</NodeID>
              <SpeakerGuid>cccc</SpeakerGuid><ListenerGuid>dddd</ListenerGuid>
              <Links/>
              <Conditionals><Components/></Conditionals>
              <OnEnterScripts/><OnExitScripts/><OnUpdateScripts/>
              <DisplayType>Conversation</DisplayType><Persistence>None</Persistence>
            </FlowChartNode>
          </Nodes>
        </ConversationData>
        """;

    private static XElement OnlyLink(string xml) => XDocument.Parse(xml).Descendants("FlowChartLink").Single();

    private static string SaveLink(string originalXml, int weight, string display) =>
        Poe1ConversationSerializer.Serialize(originalXml, new ConversationEditSnapshot(
            [Node(0, links: [new LinkEditSnapshot(0, 1, weight, display, false)]), Node(1)]));

    [Fact]
    public void Serialize_LinkWithoutDefaults_Unchanged_DoesNotAddElements()
    {
        // What the parser yields for the missing elements: weight 1, display "".
        var link = OnlyLink(SaveLink(LinkWithoutDefaultsXml, 1, ""));

        Assert.Null(link.Element("RandomWeight"));
        Assert.Null(link.Element("QuestionNodeTextDisplay"));
        Assert.NotNull(link.Element("PointsToGhost"));   // the rest of the link is preserved
        Assert.NotNull(link.Element("ClassExtender"));
    }

    [Fact]
    public void Serialize_LinkWithoutDefaults_ExplicitDefaults_DoesNotAddElements()
    {
        var link = OnlyLink(SaveLink(LinkWithoutDefaultsXml, 1, "ShowOnce"));

        Assert.Null(link.Element("RandomWeight"));
        Assert.Null(link.Element("QuestionNodeTextDisplay"));
    }

    [Fact]
    public void Serialize_LinkWithoutDefaults_NonDefaultValues_AreAdded()
    {
        var link = OnlyLink(SaveLink(LinkWithoutDefaultsXml, 3, "ShowAlways"));

        Assert.Equal("3",          (string?)link.Element("RandomWeight"));
        Assert.Equal("ShowAlways", (string?)link.Element("QuestionNodeTextDisplay"));
    }

    [Fact]
    public void Serialize_LinkWithElements_UpdatesThem()
    {
        // Elements the original file already writes keep being written, even at the default.
        var link = OnlyLink(SaveLink(TwoNodeXml, 1, "ShowAlways"));

        Assert.Equal("1",          (string?)link.Element("RandomWeight"));
        Assert.Equal("ShowAlways", (string?)link.Element("QuestionNodeTextDisplay"));
    }

    [Fact]
    public void Serialize_LinkWithElements_EmptyDisplay_RemovesElement()
    {
        // "" is not a valid QuestionNodeDisplayType; absent means ShowOnce to the game.
        var link = OnlyLink(SaveLink(TwoNodeXml, 1, ""));

        Assert.Null(link.Element("QuestionNodeTextDisplay"));
    }

    [Fact]
    public void Serialize_NewLink_DefaultValues_AreOmitted()
    {
        // Importers and the canvas create links with display "" and weight 1.
        var snapshot = new ConversationEditSnapshot(
            [Node(0), Node(1, links: [new LinkEditSnapshot(1, 0, 1, "", false)])]);
        var doc  = XDocument.Parse(Poe1ConversationSerializer.Serialize(TwoNodeXml, snapshot));
        var link = doc.Descendants("FlowChartLink").Single(l => (int)l.Element("FromNodeID")! == 1);

        Assert.Null(link.Element("RandomWeight"));
        Assert.Null(link.Element("QuestionNodeTextDisplay"));
    }

    [Fact]
    public void Serialize_NewLink_NonDefaultValues_AreWritten()
    {
        var snapshot = new ConversationEditSnapshot(
            [Node(0), Node(1, links: [new LinkEditSnapshot(1, 0, 2, "ShowNever", false)])]);
        var doc  = XDocument.Parse(Poe1ConversationSerializer.Serialize(TwoNodeXml, snapshot));
        var link = doc.Descendants("FlowChartLink").Single(l => (int)l.Element("FromNodeID")! == 1);

        Assert.Equal("2",         (string?)link.Element("RandomWeight"));
        Assert.Equal("ShowNever", (string?)link.Element("QuestionNodeTextDisplay"));
    }

    // ── #129: the game reads RandomWeight as an int ──────────────────────────────
    // XmlSerializer cannot parse "1.5" into DialogueLink.RandomWeight (int), so the whole
    // conversation would fail to load. The weight is an int end to end; this pins the text.

    [Fact]
    public void Serialize_ExistingLink_Weight_IsWrittenAsInteger()
    {
        var link = OnlyLink(SaveLink(TwoNodeXml, 4, "ShowOnce"));

        Assert.Equal("4", (string?)link.Element("RandomWeight"));
    }

    [Fact]
    public void Serialize_LinkWithoutDefaults_RoundTripsThroughParser()
    {
        var nodes = Poe1ConversationParser.ParseXml(SaveLink(LinkWithoutDefaultsXml, 1, ""));
        var link  = Assert.Single(nodes.First(n => n.NodeId == 0).Links);

        Assert.Equal(1f, link.RandomWeight);
        Assert.Equal("", link.QuestionNodeTextDisplay);
    }

    // ── #113: node types the editor does not model survive a save ────────────────
    // The parser files BankNode and TriggerConversationNode under SpeakerCategory.Script.
    // Deriving xsi:type from the category alone rewrote them as ScriptNode, and the game
    // then dropped their type-specific data (ChildNodeIDs, ConversationFilename, ...).

    private const string UnmodelledTypesXml = """
        <ConversationData xmlns:xsi="http://www.w3.org/2001/XMLSchema-instance">
          <Nodes>
            <FlowChartNode xsi:type="BankNode">
              <NodeID>0</NodeID>
              <Links/>
              <Conditionals><Components/></Conditionals>
              <OnEnterScripts/><OnExitScripts/><OnUpdateScripts/>
              <BankNodePlayType>PlayRandom</BankNodePlayType>
              <ChildNodeIDs><int>1</int></ChildNodeIDs>
            </FlowChartNode>
            <FlowChartNode xsi:type="TriggerConversationNode">
              <NodeID>1</NodeID>
              <Links/>
              <Conditionals><Components/></Conditionals>
              <OnEnterScripts/><OnExitScripts/><OnUpdateScripts/>
              <DisplayType>Conversation</DisplayType><Persistence>None</Persistence>
              <ConversationFilename>companions/cv_other</ConversationFilename>
              <StartNodeID>7</StartNodeID>
            </FlowChartNode>
          </Nodes>
        </ConversationData>
        """;

    private static XElement NodeById(XDocument doc, int id) =>
        doc.Descendants("FlowChartNode").First(n => (int)n.Element("NodeID")! == id);

    private static NodeEditSnapshot ScriptCategoryNode(int id) =>
        Node(id) with { SpeakerCategory = SpeakerCategory.Script, DisplayType = "", Persistence = "" };

    [Fact]
    public void Serialize_BankNode_KeepsTypeAndBankData()
    {
        var snapshot = new ConversationEditSnapshot([ScriptCategoryNode(0), ScriptCategoryNode(1)]);
        var node0    = NodeById(XDocument.Parse(Poe1ConversationSerializer.Serialize(UnmodelledTypesXml, snapshot)), 0);

        Assert.Equal("BankNode",   node0.Attribute(XsiNs + "type")?.Value);
        Assert.Equal("PlayRandom", (string?)node0.Element("BankNodePlayType"));
        Assert.Equal("1",          (string?)node0.Element("ChildNodeIDs")?.Element("int"));
    }

    [Fact]
    public void Serialize_TriggerConversationNode_KeepsTypeAndTarget()
    {
        var snapshot = new ConversationEditSnapshot([ScriptCategoryNode(0), ScriptCategoryNode(1)]);
        var node1    = NodeById(XDocument.Parse(Poe1ConversationSerializer.Serialize(UnmodelledTypesXml, snapshot)), 1);

        Assert.Equal("TriggerConversationNode", node1.Attribute(XsiNs + "type")?.Value);
        Assert.Equal("companions/cv_other",     (string?)node1.Element("ConversationFilename"));
        Assert.Equal("7",                       (string?)node1.Element("StartNodeID"));
    }

    [Theory]
    [InlineData(SpeakerCategory.Npc,      "TalkNode")]
    [InlineData(SpeakerCategory.Narrator, "TalkNode")]
    [InlineData(SpeakerCategory.Player,   "PlayerResponseNode")]
    public void Serialize_BankNode_UserChangesCategory_TypeFollowsCategory(SpeakerCategory category, string expected)
    {
        var snapshot = new ConversationEditSnapshot(
            [ScriptCategoryNode(0) with { SpeakerCategory = category }, ScriptCategoryNode(1)]);
        var node0 = NodeById(XDocument.Parse(Poe1ConversationSerializer.Serialize(UnmodelledTypesXml, snapshot)), 0);

        Assert.Equal(expected, node0.Attribute(XsiNs + "type")?.Value);
    }

    [Fact]
    public void Serialize_TalkNode_UserChangesToScript_BecomesScriptNode()
    {
        // The existing explicit-change path is unaffected.
        var snapshot = new ConversationEditSnapshot([ScriptNode(0), Node(1)]);
        var node0    = NodeById(XDocument.Parse(Poe1ConversationSerializer.Serialize(TwoNodeXml, snapshot)), 0);

        Assert.Equal("ScriptNode", node0.Attribute(XsiNs + "type")?.Value);
    }

    [Fact]
    public void Serialize_NonEmptyEnumValues_AreStillWritten()
    {
        var snapshot = new ConversationEditSnapshot(
            [Node(0) with { DisplayType = "Bark", Persistence = "OncePerConversation" }, Node(1)]);
        var doc   = XDocument.Parse(Poe1ConversationSerializer.Serialize(TwoNodeXml, snapshot));
        var node0 = doc.Descendants("FlowChartNode").First(n => (int)n.Element("NodeID")! == 0);

        Assert.Equal("Bark",                (string?)node0.Element("DisplayType"));
        Assert.Equal("OncePerConversation", (string?)node0.Element("Persistence"));
    }

    // ── #141: PoE1 links have no conditions ─────────────────────────────────────
    // PoE1's FlowChartLink has no Conditionals (only PoE2's does), so a condition saved on a
    // link does nothing in game. The serializer must never add the element. 1,437 shipped
    // links do carry an empty one, which an unchanged save keeps as it is.

    private static readonly ConditionLeaf AnyCondition =
        new("Boolean IsGlobalValue(String, Operator, Int32)", ["a", "EqualTo", "1"], false, "And");

    private static LinkEditSnapshot ConditionedLink(int from, int to) =>
        new LinkEditSnapshot(from, to, 1, "", true) { Conditions = [AnyCondition] };

    [Fact]
    public void Serialize_NewLink_HasNoConditionals_EvenWhenTheSnapshotHasConditions()
    {
        var snapshot = new ConversationEditSnapshot([Node(0), Node(1, links: [ConditionedLink(1, 0)])]);
        var doc  = XDocument.Parse(Poe1ConversationSerializer.Serialize(TwoNodeXml, snapshot));
        var link = doc.Descendants("FlowChartLink").Single(l => (int)l.Element("FromNodeID")! == 1);

        Assert.Null(link.Element("Conditionals"));
    }

    [Fact]
    public void Serialize_LinkOnNewNode_HasNoConditionals()
    {
        var snapshot = new ConversationEditSnapshot([Node(0), Node(1), Node(2, links: [ConditionedLink(2, 0)])]);
        var doc  = XDocument.Parse(Poe1ConversationSerializer.Serialize(TwoNodeXml, snapshot));
        var link = doc.Descendants("FlowChartLink").Single(l => (int)l.Element("FromNodeID")! == 2);

        Assert.Null(link.Element("Conditionals"));
    }

    [Fact]
    public void Serialize_ExistingLinkWithoutConditionals_DoesNotGainOne()
    {
        var xml = LinkWithoutDefaultsXml.Replace(
            "<Conditionals><Components/></Conditionals><ClassExtender>", "<ClassExtender>");
        var snapshot = new ConversationEditSnapshot([Node(0, links: [ConditionedLink(0, 1)]), Node(1)]);

        var link = OnlyLink(Poe1ConversationSerializer.Serialize(xml, snapshot));

        Assert.Null(link.Element("Conditionals"));
    }

    [Fact]
    public void Serialize_ExistingLinkWithEmptyConditionals_KeepsItEmpty()
    {
        var snapshot = new ConversationEditSnapshot([Node(0, links: [ConditionedLink(0, 1)]), Node(1)]);

        var link = OnlyLink(Poe1ConversationSerializer.Serialize(TwoNodeXml, snapshot));

        Assert.Empty(link.Element("Conditionals")!.Element("Components")!.Elements());
    }

    // â”€â”€ issue 164: every link is a DialogueLink to the game â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€
    // Without xsi:type="DialogueLink" the game's XmlSerializer reads a plain FlowChartLink,
    // which has no RandomWeight or QuestionNodeTextDisplay, and silently drops both.

    private static string? LinkXsiType(string xml, int from, int to) =>
        (string?)XDocument.Parse(xml).Descendants("FlowChartLink")
            .Single(l => (int)l.Element("FromNodeID")! == from && (int)l.Element("ToNodeID")! == to)
            .Attribute(XsiNs + "type");

    [Fact]
    public void Serialize_NewLinkOnExistingNode_IsADialogueLink()
    {
        var snapshot = new ConversationEditSnapshot(
            [Node(0), Node(1, links: [new LinkEditSnapshot(1, 0, 1, "ShowAlways", false)])]);

        Assert.Equal("DialogueLink",
            LinkXsiType(Poe1ConversationSerializer.Serialize(TwoNodeXml, snapshot), 1, 0));
    }

    [Fact]
    public void Serialize_LinkOnNewNode_IsADialogueLink()
    {
        var snapshot = new ConversationEditSnapshot(
            [Node(0), Node(1), Node(99, links: [new LinkEditSnapshot(99, 1, 1, "", false)])]);

        Assert.Equal("DialogueLink",
            LinkXsiType(Poe1ConversationSerializer.Serialize(TwoNodeXml, snapshot), 99, 1));
    }

    // Repairs files written by editor builds that had issue 164.
    [Fact]
    public void Serialize_KeptLinkWithoutXsiType_BecomesADialogueLink() =>
        Assert.Equal("DialogueLink", LinkXsiType(SaveLink(TwoNodeXml, 1, "ShowOnce"), 0, 1));

    [Fact]
    public void Serialize_KeptDialogueLink_KeepsOneXsiType()
    {
        var xml  = SaveLink(LinkWithoutDefaultsXml, 1, "");
        var link = OnlyLink(xml);

        Assert.Equal("DialogueLink", LinkXsiType(xml, 0, 1));
        Assert.Single(link.Attributes());
    }

    // Issue 353: an edited node must keep its PlayType / IsQuestionNode on save.
    [Fact]
    public void Serialize_KeepsPlayTypeAndIsQuestionNode()
    {
        // Insert into the first node only (the first <VOFilename/> in the fixture).
        const string anchor = "<VOFilename/>";
        var at  = TwoNodeXml.IndexOf(anchor, StringComparison.Ordinal) + anchor.Length;
        var xml = TwoNodeXml.Insert(at, "<PlayType>CycleStop</PlayType><IsQuestionNode>true</IsQuestionNode>");
        var parsed = Poe1ConversationParser.ParseXml(xml);
        Assert.Equal("CycleStop", parsed[0].PlayType);

        var snapshot = new ConversationEditSnapshot([Node(0, "edited") with { PlayType = "CycleStop", IsQuestionNode = true }, Node(1)]);
        var saved = Poe1ConversationParser.ParseXml(Poe1ConversationSerializer.Serialize(xml, snapshot));

        Assert.Equal("edited", saved[0].SpeakerGuid);
        Assert.Equal("CycleStop", saved[0].PlayType);
        Assert.True(saved[0].IsQuestionNode);
    }

    // Issue 359: a link moved on the canvas is saved in its new place. Nodes 0..2 on the canvas, so node 2 is
    // new to the file; node 0 links to 1 then 2, and the move puts 2 first.
    [Fact]
    public void ReorderedNode_SavesNewOrder()
    {
        var canvas = new DialogEditor.ViewModels.ConversationViewModel(new DialogEditor.Tests.Helpers.StubDispatcher()) { IsEditable = true };
        var nodes = Enumerable.Range(0, 3).Select(id =>
        {
            var vm = new DialogEditor.ViewModels.NodeViewModel(
                new ConversationNode(id, false, SpeakerCategory.Npc, "aaaa", "", [], [], [], "Conversation", "None"),
                new StringEntry(id, "text", ""));
            vm.Input.Owner = vm;
            vm.Output.Owner = vm;
            canvas.Nodes.Add(vm);
            return vm;
        }).ToArray();
        canvas.Connections.Add(new DialogEditor.ViewModels.ConnectionViewModel(nodes[0].Output, nodes[1].Input));
        var second = new DialogEditor.ViewModels.ConnectionViewModel(nodes[0].Output, nodes[2].Input);
        canvas.Connections.Add(second);

        canvas.MoveLinkEarlierCommand.Execute(second);

        var saved = Poe1ConversationParser.ParseXml(Poe1ConversationSerializer.Serialize(TwoNodeXml, canvas.BuildSnapshot()));
        Assert.Equal([2, 1], saved.First(n => n.NodeId == 0).Links.Select(l => l.ToNodeId));
    }

    // The game declares SpeakerGuid and ListenerGuid as Guid, and XmlSerializer throws on an
    // empty one, so the whole conversation fails to load. "Add node" and every importer make
    // nodes with neither set.
    [Fact]
    public void Serialize_NewNodeWithoutSpeakerOrListener_WritesNoEmptyGuid()
    {
        var blank = Node(5, speaker: "") with { ListenerGuid = "" };
        var xml   = Poe1ConversationSerializer.Serialize(TwoNodeXml, new ConversationEditSnapshot([Node(0), Node(1), blank]));

        AssertNoEmptyGuid(xml);
        var saved = Poe1ConversationParser.ParseXml(xml).Single(n => n.NodeId == 5);
        Assert.Equal("", saved.SpeakerGuid);
        Assert.Equal(SpeakerCategory.Npc, saved.SpeakerCategory);   // zeros would read back as Narrator
    }

    [Fact]
    public void Serialize_ExistingNodeWithSpeakerCleared_WritesNoEmptyGuid()
    {
        var cleared = Node(0, speaker: "") with { ListenerGuid = "" };

        AssertNoEmptyGuid(Poe1ConversationSerializer.Serialize(TwoNodeXml, new ConversationEditSnapshot([cleared, Node(1)])));
    }

    private static void AssertNoEmptyGuid(string xml) =>
        Assert.DoesNotContain(XDocument.Parse(xml).Descendants(),
            e => e.Name.LocalName is "SpeakerGuid" or "ListenerGuid" && e.Value.Length == 0);
}
