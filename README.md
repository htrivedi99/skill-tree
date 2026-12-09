# skill-tree

Skills for game development with Claude: each one is a self-contained recipe (a `SKILL.md` plus any code it needs) that teaches an AI agent how to build one specific thing well.

<p align="center">
  <img src="vfx/stylized-fire/media/campfire_colours.gif" alt="Stylized campfire built with the stylized-fire skill, shifting from orange to green, blue, red and purple" width="560">
  <br>
  <em>Made with <a href="vfx/stylized-fire/">stylized-fire</a>. <a href="vfx/stylized-fire/media/campfire.mp4">Watch the full clip with sound (mp4)</a>.</em>
</p>

## Skills

| Branch | Skill | What it does |
|---|---|---|
| VFX | [stylized-fire](vfx/stylized-fire/) | A stylized (cartoon/toon) particle fire for Unity URP: a single HLSL shader, a prefab built from code, one size control from campfire to inferno, recolouring and colour shifts, and a cozy night-campfire scene setup. |

## Using a skill

**Claude Code:** copy a skill's folder into `~/.claude/skills/` (for all projects) or `.claude/skills/` (for one project). Claude picks it up when a request matches the skill's description.

**Other agents:** point the agent at the skill's `SKILL.md`. It is plain Markdown.

Some skills ship a ready-to-use kit (for example `vfx/stylized-fire/unity/`). The skill's `SKILL.md` explains how to drop the kit into your project.

## Layout

```
skill-tree/
  vfx/            visual effects
    stylized-fire/
      SKILL.md
      unity/      drop-in Unity kit (shader, scripts, editor builder)
```

More branches (animation, lighting, audio, and so on) get added as skills are written.

## License

[MIT](LICENSE): free to use in your own games and projects, commercial ones included.
