# Project: Civilization (Unity 6 URP)
- Engine: Unity 6.7 LTS (`6000.7.1f1`), URP (Universal 3D). Target: stylized 3D settlement-management + monster-ecosystem strategy game.
- Architecture: Decouple pure simulation data/logic from 3D visuals. Use C# structs, pure classes, and `ScriptableObject` definitions under `Assets/_Project/Data`.
- Performance guardrails: No `FindObjectOfType` or heavy allocations inside `Update()`. Use a central `SimulationClock` tick system for economy/population updates instead of per-actor loops.
- Structure: Keep all custom scripts in `Assets/_Project/Scripts/{Core,Economy,Monsters,Territory,UI}`. Do not touch `Library/`, `Temp/`, or `Logs/`.
- Code style: Clean C# with XML doc comments on public methods, serialized private fields (`[SerializeField] private`), and minimal dependencies.
