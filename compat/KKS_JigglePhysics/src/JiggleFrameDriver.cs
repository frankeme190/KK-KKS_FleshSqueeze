using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.LowLevel;

namespace KksJigglePhysics
{
    internal static class JiggleFrameDriver
    {
        private struct PostLateSimulationMarker { }

        private static Action _callback;
        private static bool _installed;
        private static bool _stepping;
        private static int _lastFrame = -1;

        public static bool IsInstalled { get { return _installed; } }

        public static bool Install(Action callback)
        {
            if (_installed)
                return true;
            _callback = callback;
            PlayerLoopSystem loop = PlayerLoop.GetCurrentPlayerLoop();
            RemoveMarkers(ref loop);
            PlayerLoopSystem marker = new PlayerLoopSystem
            {
                type = typeof(PostLateSimulationMarker),
                updateDelegate = Invoke
            };
            if (!InsertAtEnd(ref loop, "PreLateUpdate", marker))
            {
                _callback = null;
                return false;
            }
            PlayerLoop.SetPlayerLoop(loop);
            _lastFrame = -1;
            _installed = true;
            return true;
        }

        public static void Uninstall()
        {
            if (!_installed)
            {
                _callback = null;
                return;
            }
            PlayerLoopSystem loop = PlayerLoop.GetCurrentPlayerLoop();
            RemoveMarkers(ref loop);
            PlayerLoop.SetPlayerLoop(loop);
            _installed = false;
            _callback = null;
            _stepping = false;
            _lastFrame = -1;
        }

        private static void Invoke()
        {
            if (_stepping || _callback == null || _lastFrame == Time.frameCount)
                return;
            _lastFrame = Time.frameCount;
            _stepping = true;
            try
            {
                _callback();
            }
            finally
            {
                _stepping = false;
            }
        }

        private static bool InsertAtEnd(ref PlayerLoopSystem loop, string parentName, PlayerLoopSystem system)
        {
            if (loop.subSystemList == null)
                return false;
            for (int i = 0; i < loop.subSystemList.Length; i++)
            {
                PlayerLoopSystem child = loop.subSystemList[i];
                if (child.type == null || child.type.Name != parentName || child.subSystemList == null)
                    continue;
                List<PlayerLoopSystem> list = new List<PlayerLoopSystem>(child.subSystemList);
                list.Add(system);
                child.subSystemList = list.ToArray();
                loop.subSystemList[i] = child;
                return true;
            }
            for (int i = 0; i < loop.subSystemList.Length; i++)
            {
                PlayerLoopSystem child = loop.subSystemList[i];
                if (InsertAtEnd(ref child, parentName, system))
                {
                    loop.subSystemList[i] = child;
                    return true;
                }
            }
            return false;
        }

        private static void RemoveMarkers(ref PlayerLoopSystem loop)
        {
            if (loop.subSystemList == null)
                return;
            List<PlayerLoopSystem> list = new List<PlayerLoopSystem>(loop.subSystemList.Length);
            for (int i = 0; i < loop.subSystemList.Length; i++)
            {
                PlayerLoopSystem child = loop.subSystemList[i];
                if (child.type == typeof(PostLateSimulationMarker))
                    continue;
                RemoveMarkers(ref child);
                list.Add(child);
            }
            loop.subSystemList = list.ToArray();
        }
    }
}
