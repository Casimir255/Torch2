# For coding agents

**Making a plugin for Torch2?** Read [skills/torch2-plugin/SKILL.md](skills/torch2-plugin/SKILL.md) first. It is a skill in the open Agent Skills format, and also works outside this repository: copy the folder `skills/torch2-plugin` to where your tool looks for skills.

**Changing Torch2 itself?**

- [README.md](README.md) explains the programs, and `Torch2.PluginsAPI` is what plugins are built with. Compiled plugins depend on it, so don't rename or remove its public members.
- `Build.ps1` builds everything and runs all tests. It needs Windows, the .NET 10 SDK and the game's files in `Torch2.SE1/DedicatedServer64`.
- When you change how plugins load, their settings, commands or pages, update `skills/torch2-plugin` too. Its example is built and loaded by the tests.
