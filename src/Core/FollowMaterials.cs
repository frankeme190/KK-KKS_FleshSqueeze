using System;
using System.Collections.Generic;

namespace FleshSqueeze.Core
{
    public sealed class FollowMaterialMember
    {
        public BindingRecord Binding;
        public int Part;
        public string Id => Binding.Id + ":" + Part;
        public FollowSettings Settings => Binding.FollowAt(Part);
    }

    // Source groups and shared actual meshes form connected material components.
    // Cards retain their independent contact settings and field identities.
    public sealed class FollowMaterials
    {
        readonly Dictionary<string, List<FollowMaterialMember>> scopes = new Dictionary<string, List<FollowMaterialMember>>();
        readonly List<List<FollowMaterialMember>> components = new List<List<FollowMaterialMember>>();
        public FollowMaterials(DocumentState state, Func<BindingRecord, int, string> meshKey = null)
        {
            var members = new List<FollowMaterialMember>();
            foreach (var b in state.Bindings) for (int p = 0; p <= b.Variants.Count; p++) members.Add(new FollowMaterialMember { Binding = b, Part = p });
            members.Sort((a, b) => { int c = string.CompareOrdinal(a.Binding.Id, b.Binding.Id); return c != 0 ? c : a.Part.CompareTo(b.Part); });
            var parents = new int[members.Count]; var meshes = new Dictionary<string, int>(); var groups = new Dictionary<string, int>();
            for (int i = 0; i < members.Count; i++)
            {
                parents[i] = i; var m = members[i]; int prior;
                string key = meshKey == null ? m.Binding.SourceAt(m.Part).Key + (m.Binding.Scope == "coordinate" ? "|coordinate:" + m.Binding.Coordinate : "") : meshKey(m.Binding, m.Part);
                if (meshes.TryGetValue(key, out prior)) Join(parents, i, prior); else meshes.Add(key, i);
                if (m.Binding.SourceGroup) { if (groups.TryGetValue(m.Binding.Id, out prior)) Join(parents, i, prior); else groups.Add(m.Binding.Id, i); }
            }
            var byRoot = new Dictionary<int, List<FollowMaterialMember>>();
            for (int i = 0; i < members.Count; i++)
            {
                int root = Root(parents, i); List<FollowMaterialMember> list;
                if (!byRoot.TryGetValue(root, out list)) byRoot.Add(root, list = new List<FollowMaterialMember>());
                list.Add(members[i]);
            }
            foreach (var list in byRoot.Values)
            {
                int existing = list.FindIndex(m => m.Settings.SharedMaterial);
                if (existing > 0) { var canonical = list[existing]; list.RemoveAt(existing); list.Insert(0,canonical); }
                components.Add(list);
                foreach (var m in list) scopes.Add(m.Id, list);
            }
        }
        static int Root(int[] parents, int i) { while (parents[i] != i) { parents[i] = parents[parents[i]]; i = parents[i]; } return i; }
        static void Join(int[] parents, int a, int b) { a = Root(parents, a); b = Root(parents, b); if (a != b) parents[Math.Max(a, b)] = Math.Min(a, b); }
        public List<FollowMaterialMember> Scope(BindingRecord binding, int part) => scopes[binding.Id + ":" + part];
        public FollowSettings Material(BindingRecord binding, int part) => Scope(binding, part)[0].Settings;
        public FollowSettings Material(string memberId) => scopes[memberId][0].Settings;
        public void Unify()
        {
            foreach (var list in components)
            {
                var material = list[0].Settings;
                foreach (var member in list)
                {
                    var s = member.Settings;
                    if (!Same(material,s))
                    {
                        if (s.MaterialBeforeSharing == null)
                        {
                            var backup = s.Copy(); backup.MaterialBeforeSharing = null; backup.Groups.Clear(); backup.FollowId = backup.RigidityId = backup.FixedId = null;
                            s.MaterialBeforeSharing = backup;
                        }
                        Copy(material,s);
                    }
                    s.SharedMaterial = true;
                }
            }
        }

        public static void Copy(FollowSettings from, FollowSettings to)
        {
            to.Algorithm = from.Algorithm; to.Preserve = from.Preserve; to.Correction = from.Correction;
            to.Thickness = from.Thickness; to.ThicknessRange = from.ThicknessRange; to.Volume = from.Volume;
            to.MaxMove = from.MaxMove; to.Nodes = from.Nodes; to.Iterations = from.Iterations; to.BalancedConstraints = from.BalancedConstraints;
            var a = from.Shell ?? new ShellSettings(); var b = to.Shell ?? (to.Shell = new ShellSettings());
            b.SoftMin = a.SoftMin; b.SoftMax = a.SoftMax; b.HardMin = a.HardMin; b.HardMax = a.HardMax;
            b.Strain = a.Strain; b.Bending = a.Bending; b.Rigid = a.Rigid; b.Thickness = a.Thickness; b.Volume = a.Volume;
            b.AreaFloor = a.AreaFloor; b.LinearIterations = a.LinearIterations; b.Tolerance = a.Tolerance; b.Integration = a.Integration;
        }
        public static bool Same(FollowSettings a, FollowSettings b)
        {
            if (a.Algorithm != b.Algorithm || a.Preserve != b.Preserve || a.Correction != b.Correction || a.Thickness != b.Thickness || a.ThicknessRange != b.ThicknessRange || a.Volume != b.Volume || a.MaxMove != b.MaxMove || a.Nodes != b.Nodes || a.Iterations != b.Iterations || a.BalancedConstraints != b.BalancedConstraints) return false;
            var x = a.Shell; var y = b.Shell;
            return x.SoftMin == y.SoftMin && x.SoftMax == y.SoftMax && x.HardMin == y.HardMin && x.HardMax == y.HardMax && x.Strain == y.Strain && x.Bending == y.Bending && x.Rigid == y.Rigid && x.Thickness == y.Thickness && x.Volume == y.Volume && x.AreaFloor == y.AreaFloor && x.LinearIterations == y.LinearIterations && x.Tolerance == y.Tolerance && x.Integration == y.Integration;
        }
        public static void Contact(FollowSettings from, FollowSettings to)
        {
            to.Enabled = from.Enabled; to.Strength = from.Strength; to.Range = from.Range; to.SetGap = from.SetGap; to.Gap = from.Gap;
            to.StableContact = from.StableContact; to.Shell.Attachment = from.Shell.Attachment;
            to.FollowId = from.FollowId; to.RigidityId = from.RigidityId; to.FixedId = from.FixedId; to.Groups = from.Groups;
        }
    }

    public sealed class FollowMaterialChange
    {
        public string BindingId;
        public int Part;
        public FollowSettings Before, After;
        public void Apply(DocumentState state, bool forward)
        {
            var b = state.Bindings.Find(v => v.Id == BindingId);
            if (b != null && Part <= b.Variants.Count) FollowMaterials.Copy(forward ? After : Before, b.FollowAt(Part));
        }
    }
}
