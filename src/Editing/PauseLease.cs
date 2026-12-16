using System;
using System.Collections.Generic;
using System.Linq;
using FleshSqueeze.Core;
using FleshSqueeze.Runtime;
using UnityEngine;

namespace FleshSqueeze.Editing
{
    public sealed class PauseLease : IDisposable
    {
        readonly Animator[] animators;
        readonly float[] speeds;
        readonly bool[] enabled;
#if !KK
        readonly bool[] keep;
#endif
        readonly Transform[] transforms;
        readonly Vector3[] positions, scales;
        readonly Quaternion[] rotations;
        readonly Transform root;
        bool disposed;
        public PauseLease(ChaControl character)
        {
            root = character.transform;
            animators = character.GetComponentsInChildren<Animator>(true);
            speeds = animators.Select(a => a.speed).ToArray();
            enabled = animators.Select(a => a.enabled).ToArray();
#if !KK
            keep = animators.Select(a => a.keepAnimatorControllerStateOnDisable).ToArray();
#endif
            foreach (var a in animators)
            {
#if !KK
                a.keepAnimatorControllerStateOnDisable = true;
#endif
                a.speed = 0;
#if !KK
                a.enabled = false;
#endif
            }

            transforms = character.GetComponentsInChildren<Transform>(true);
            positions = transforms.Select(t => t.localPosition).ToArray();
            rotations = transforms.Select(t => t.localRotation).ToArray();
            scales = transforms.Select(t => t.localScale).ToArray();
            MeshInterop.Pause(root, true);
        }

        public void Freeze()
        {
            for (int i = 0; i < animators.Length; i++)
                if (animators[i] != null)
#if KK
                    animators[i].speed = 0;
#else
                    animators[i].enabled = false;
#endif
            for (int i = 0; i < transforms.Length; i++)
                if (transforms[i] != null)
                {
                    transforms[i].localPosition = positions[i];
                    transforms[i].localRotation = rotations[i];
                    transforms[i].localScale = scales[i];
                }
        }

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            MeshInterop.Pause(root, false);
            for (int i = 0; i < animators.Length; i++)
                if (animators[i] != null)
                {
                    if (animators[i].speed == 0)
                        animators[i].speed = speeds[i];
                    if (!animators[i].enabled)
                        animators[i].enabled = enabled[i];
#if !KK
                    if (animators[i].keepAnimatorControllerStateOnDisable)
                        animators[i].keepAnimatorControllerStateOnDisable = keep[i];
#endif
                }
        }
    }
}
