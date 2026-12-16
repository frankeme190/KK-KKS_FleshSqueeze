using System;
using System.Collections.Generic;
using System.Diagnostics;
using UnityEngine;

namespace FleshSqueeze.Runtime
{
    // Visits inactive objects too, with bounded work even for a root with many children.
    public sealed class SceneWalk
    {
        sealed class Cursor
        {
            public Transform Node;
            public int Child = -1;
        }

        readonly Stack<Cursor> stack = new Stack<Cursor>();
        readonly HashSet<int> seen = new HashSet<int>();
        readonly Action<Transform> visit;
        readonly Func<Transform, bool> skip;
        readonly Stopwatch watch = new Stopwatch();
        public int Visited { get; private set; }

        public bool Complete
        {
            get
            {
                return stack.Count == 0;
            }
        }

        public SceneWalk(IEnumerable<Transform> roots, Action<Transform> visit, Func<Transform, bool> skip = null)
        {
            this.visit = visit;
            this.skip = skip;
            foreach (var root in roots)
                if (root != null)
                    stack.Push(new Cursor { Node = root });
        }

        public void Step(double milliseconds = 2, int maxSteps = 512)
        {
            watch.Reset();
            watch.Start();
            for (int work = 0; stack.Count > 0 && work < maxSteps; work++)
            {
                var cursor = stack.Peek();
                if (cursor.Node == null)
                {
                    stack.Pop();
                    continue;
                }

                if (cursor.Child < 0)
                {
                    if (!seen.Add(cursor.Node.GetInstanceID()))
                    {
                        stack.Pop();
                        continue;
                    }

                    if (skip != null && skip(cursor.Node))
                    {
                        stack.Pop();
                        continue;
                    }

                    cursor.Child = 0;
                    Visited++;
                    visit(cursor.Node);
                }
                else if (cursor.Child < cursor.Node.childCount)
                    stack.Push(new Cursor { Node = cursor.Node.GetChild(cursor.Child++) });
                else
                    stack.Pop();
                if (watch.Elapsed.TotalMilliseconds >= milliseconds)
                    break;
            }
        }
    }

    // Collect renderers natively; empty transforms and bones do not need metadata visits.
    public sealed class RendererWalk
    {
        readonly Queue<Transform> roots = new Queue<Transform>();
        readonly HashSet<int> seen = new HashSet<int>();
        readonly Action<Transform> visit, discover;
        readonly Func<Transform, bool> skip;
        readonly Stopwatch watch = new Stopwatch();
        Renderer[] renderers;
        int next;
        public int Visited { get; private set; }
        public bool Complete => roots.Count == 0 && renderers == null;

        public RendererWalk(IEnumerable<Transform> values, Action<Transform> visit, Action<Transform> discover, Func<Transform, bool> skip)
        {
            this.visit = visit; this.discover = discover; this.skip = skip;
            foreach (var root in values) if (root != null) roots.Enqueue(root);
        }

        public void Step(double milliseconds = 2, int maxSteps = 128)
        {
            watch.Reset(); watch.Start();
            for (int work = 0; !Complete && work < maxSteps; work++)
            {
                if (renderers == null)
                {
                    var root = roots.Dequeue();
                    if (root == null || skip(root)) continue;
                    discover(root);
                    renderers = root.GetComponentsInChildren<Renderer>(true);
                    next = 0;
                }
                else if (next < renderers.Length)
                {
                    var renderer = renderers[next++];
                    if (renderer == null) continue;
                    var node = renderer.transform;
                    if (seen.Add(node.GetInstanceID()) && !skip(node))
                    {
                        Visited++;
                        visit(node);
                    }
                }
                else
                    renderers = null;
                if (watch.Elapsed.TotalMilliseconds >= milliseconds) break;
            }
        }
    }
}
