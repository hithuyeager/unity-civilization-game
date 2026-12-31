# Agent rules (multiplayer conversion)
- Unity 6 + Netcode for GameObjects 3.3.1. Scene: Assets/Scenes/NetWorld.unity. Player: Assets/_Project/NetWorldPlayer.prefab.
- Net code: Assets/_Project/Scripts/Net. Server decides everything; clients send [Rpc(SendTo.Server)] and read NetworkVariables/NetworkLists. Late joiners must see correct state.
- Do ONLY the task given. No tests, test harnesses, temp files, scripts, docs or refactors.
- Never open or run Unity, never build. I compile and test myself.
- Do not edit .unity, .prefab, .asset or .meta files. Do not change single-player behaviour.
- Add logic to existing NetworkBehaviours. If a new component on a prefab/scene is truly required, stop and ask me.
- Read only the listed files. For files over 300 lines, grep first and read only the matching parts. Never read Library/, docs/ARCHITECTURE.md or Tests/.
- Copy gameplay values from the single-player code; do not invent them.
- When done, reply with: files changed, and how to check it in 3 lines or fewer. Then stop.