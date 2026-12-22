using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Xml;
using BrightData;
using BrightWire.Helper;
using BrightWire.TreeBased;

namespace BrightWire.Models.TreeBased
{
    /// <summary>
    /// A decision tree model
    /// </summary>
    public class DecisionTree : IAmSerializable
    {
        /// <summary>
        /// Match label of the child node that receives values below a numeric split threshold
        /// </summary>
        internal const string LabelBelow = "below";

        /// <summary>
        /// Match label of the child node that receives values at or above a numeric split threshold
        /// </summary>
        internal const string LabelAbove = "above";

        /// <summary>
        /// A node in the decision tree
        /// </summary>
        public class Node : IAmSerializable
        {
            /// <summary>
            /// The nodes children
            /// </summary>
            public Node[]? Children { get; set; }

            /// <summary>
            /// The column index that is being split on
            /// </summary>
            public uint? ColumnIndex { get; set; }

            /// <summary>
            /// The value to match this node
            /// </summary>
            public string? MatchLabel { get; set; }

            /// <summary>
            /// The value to split on
            /// </summary>
            public double? Split { get; set; }

            /// <summary>
            /// This node's classification label
            /// </summary>
            public string? Classification { get; set; }

            /// <summary>
            /// Writes the node as XML
            /// </summary>
            /// <param name="writer">The XML writer</param>
            public void WriteTo(XmlWriter writer)
            {
                // iterative traversal - a recursive write could overflow the stack on very deep trees.
                // a node that has children is followed on the stack by a close marker, so the end
                // element is only written once every child and its subtree have been written
                var stack = new Stack<(Node node, bool closeElement)>();
                stack.Push((this, false));
                while (stack.Count > 0) {
                    var (node, closeElement) = stack.Pop();
                    if (closeElement) {
                        writer.WriteEndElement();
                        continue;
                    }

                    writer.WriteStartElement("node");
                    if (node.MatchLabel != null)
                        writer.WriteAttributeString("matches", node.MatchLabel);

                    if (node.Split.HasValue)
                        writer.WriteAttributeString("split", node.Split.Value.ToString(CultureInfo.InvariantCulture));
                    if (node.ColumnIndex.HasValue)
                        writer.WriteAttributeString("column", node.ColumnIndex.Value.ToString());
                    if (node.Classification != null)
                        writer.WriteAttributeString("classification", node.Classification);

                    if (node.Children is { Length: > 0 }) {
                        // children are pushed in reverse so that they are written in order
                        stack.Push((node, true));
                        for (var i = node.Children.Length - 1; i >= 0; i--)
                            stack.Push((node.Children[i], false));
                    } else {
                        writer.WriteEndElement();
                    }
                }
            }

            /// <inheritdoc />
            public void WriteTo(BinaryWriter writer) => ModelSerialisation.WriteTo(this, writer);

            /// <inheritdoc />
            public void Initialize(BrightDataContext context, BinaryReader reader) => ModelSerialisation.ReadFrom(context, reader, this);
        }

        /// <summary>
        /// The classification label column index
        /// </summary>
        public uint ClassColumnIndex { get; set; }

        /// <summary>
        /// The root of the tree
        /// </summary>
        public Node Root { get; set; } = new();

        /// <summary>
        /// Converts the tree to XML
        /// </summary>
        public string AsXml
        {
            get
            {
                var sb = new StringBuilder();
                // the writer must be disposed so that buffered xml is flushed to the string builder.
                // the scope is explicit because a `using var` would only dispose (and flush) after
                // the return value was read, producing an empty string
                using (var writer = XmlWriter.Create(new StringWriter(sb))) {
                    Root.WriteTo(writer);
                }
                return sb.ToString();
            }
        }

        /// <summary>
        /// Creates a classifier from the model
        /// </summary>
        /// <returns></returns>
        public IRowClassifier CreateClassifier()
        {
            return new DecisionTreeClassifier(this);
        }

        /// <inheritdoc />
        public void WriteTo(BinaryWriter writer) => ModelSerialisation.WriteTo(this, writer);

        /// <inheritdoc />
        public void Initialize(BrightDataContext context, BinaryReader reader) => ModelSerialisation.ReadFrom(context, reader, this);
    }
}
