#if KK
using System.Collections.Generic;
using System.Collections;
using System;
using System.IO;
using System.Xml;

namespace FleshSqueeze.Core
{
    // Unity 5.6's Mono JSON reader turns explicit null strings/arrays into empty
    // values. Omitting only null object members preserves DataContract defaults;
    // valid empty strings, arrays and null array items remain untouched.
    sealed class JsonNullReader : XmlReader
    {
        readonly XmlReader input;
        readonly List<string> containers = new List<string>();
        struct Step
        {
            public string Member;
            public int Index;
        }

        sealed class NullArray
        {
            public Step[] Path;
            public readonly List<int> Indices = new List<int>();
        }

        readonly List<Step> path = new List<Step>();
        readonly List<int> indices = new List<int>();
        readonly List<NullArray> currentArrays = new List<NullArray>();
        readonly List<NullArray> nullArrays = new List<NullArray>();
        readonly List<Step[]> nullMembers = new List<Step[]>();
        public JsonNullReader(XmlReader input)
        {
            this.input = input;
        }

        public override bool Read()
        {
            if (!input.Read())
                return false;
            while (input.NodeType == XmlNodeType.Element && input.GetAttribute("type") == "null" && input.Depth > 0 && containers.Count >= input.Depth && containers[input.Depth - 1] == "object")
            {
                var memberPath = new Step[input.Depth];
                for (int i = 1; i < input.Depth; i++)
                    memberPath[i - 1] = path[i];
                memberPath[memberPath.Length - 1] = new Step { Member = input.LocalName };
                nullMembers.Add(memberPath);
                input.Skip();
                if (input.EOF)
                    return false;
            }

            if (input.NodeType == XmlNodeType.Element)
            {
                while (containers.Count <= input.Depth)
                {
                    containers.Add(null);
                    path.Add(new Step());
                    indices.Add(0);
                    currentArrays.Add(null);
                }
                if (input.Depth > 0)
                    path[input.Depth] = containers[input.Depth - 1] == "array"
                        ? new Step { Index = indices[input.Depth - 1]++ }
                        : new Step { Member = input.LocalName };
                containers[input.Depth] = input.GetAttribute("type");
                if (containers[input.Depth] == "array")
                {
                    indices[input.Depth] = 0;
                    currentArrays[input.Depth] = null;
                }
                else if (containers[input.Depth] == "null" && input.Depth > 0 && containers[input.Depth - 1] == "array")
                {
                    int parent = input.Depth - 1;
                    var group = currentArrays[parent];
                    if (group == null)
                    {
                        group = new NullArray { Path = path.GetRange(1, parent).ToArray() };
                        currentArrays[parent] = group;
                        nullArrays.Add(group);
                    }

                    group.Indices.Add(path[input.Depth].Index);
                }
            }

            return true;
        }

        public void RestoreArrayNulls(object root)
        {
            foreach (var member in nullMembers)
            {
                object value = root;
                for (int i = 0; i < member.Length && value != null; i++)
                {
                    var step = member[i];
                    if (step.Member == null)
                        value = ((IList)value)[step.Index];
                    else
                    {
                        var field = value.GetType().GetField(step.Member);
                        if (field == null)
                            break;
                        if (i == member.Length - 1 && field.FieldType.IsValueType && Nullable.GetUnderlyingType(field.FieldType) == null)
                            throw new IOException("JSON null member in a required value field");
                        value = field.GetValue(value);
                    }
                }
            }

            foreach (var group in nullArrays)
            {
                object value = root;
                foreach (var step in group.Path)
                {
                    if (value == null)
                        break;
                    if (step.Member == null)
                        value = ((IList)value)[step.Index];
                    else
                    {
                        var field = value.GetType().GetField(step.Member);
                        value = field == null ? null : field.GetValue(value);
                    }
                }

                if (value == null)
                    continue; // Unknown extension members are ignored by DataContract.
                var list = (IList)value;
                var type = value.GetType();
                var element = type.IsArray ? type.GetElementType() : type.GetGenericArguments()[0];
                if (element.IsValueType)
                    throw new IOException("JSON null item in a required value array");
                foreach (int index in group.Indices)
                    list[index] = null;
            }
        }

        public override int AttributeCount { get { return input.AttributeCount; } }
        public override string BaseURI { get { return input.BaseURI; } }
        public override int Depth { get { return input.Depth; } }
        public override bool EOF { get { return input.EOF; } }
        public override bool HasValue { get { return input.HasValue; } }
        public override bool IsEmptyElement { get { return input.IsEmptyElement; } }
        public override string LocalName { get { return input.LocalName; } }
        public override string NamespaceURI { get { return input.NamespaceURI; } }
        public override XmlNameTable NameTable { get { return input.NameTable; } }
        public override XmlNodeType NodeType { get { return input.NodeType; } }
        public override string Prefix { get { return input.Prefix; } }
        public override ReadState ReadState { get { return input.ReadState; } }
        public override string Value { get { return input.Value; } }
        public override string GetAttribute(int i) { return input.GetAttribute(i); }
        public override string GetAttribute(string name) { return input.GetAttribute(name); }
        public override string GetAttribute(string name, string ns) { return input.GetAttribute(name, ns); }
        public override string LookupNamespace(string prefix) { return input.LookupNamespace(prefix); }
        public override bool MoveToAttribute(string name) { return input.MoveToAttribute(name); }
        public override bool MoveToAttribute(string name, string ns) { return input.MoveToAttribute(name, ns); }
        public override bool MoveToElement() { return input.MoveToElement(); }
        public override bool MoveToFirstAttribute() { return input.MoveToFirstAttribute(); }
        public override bool MoveToNextAttribute() { return input.MoveToNextAttribute(); }
        public override bool ReadAttributeValue() { return input.ReadAttributeValue(); }
        public override void ResolveEntity() { input.ResolveEntity(); }
        public override void Close() { input.Close(); }
    }
}
#endif
