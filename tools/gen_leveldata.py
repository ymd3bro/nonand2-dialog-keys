# Generates LevelData.g.cs for Nonand2DialogKeys from the game's own data.
#
#   python -I gen_leveldata.py <dump_dir> <out.cs> [--build <steam build id>]
#
# <dump_dir> holds the game's TextAssets saved as "<asset name>.txt":
#   tbbattle, tbbattlepredefined, tbcharacterupgrade, tbcharactergrowth, tbmapevent,
#   tblevel, tblevelstep, tblevelrandomcard  (JSON tables)
#   and the dialogue scripts (Yarn sources, every other file with "title:" lines).
#
# What it works out:
#   * the enemies of every battle with their level (tbbattle Pos1..Pos4 = "characterID-level")
#   * for every enemy the "stat level": the level at which the main character has the same
#     total of the six primary attributes. Enemy attributes follow the game's own rule
#     (ActorInfo.LoadEnemyDaynamicInfo): the row of tbcharacterupgrade for that exact level,
#     otherwise level 1 row + (level - 1) * growth, each attribute cut to a whole number.
#     The main character's total counts the attribute points of each level up; equipment,
#     skills and the number of enemies are not part of it.
#   * which battles a map event or an exploration level can lead to, by following the
#     dialogue scripts (jump / detour / add_event_trigger) from the event's start node.
import collections
import json
import os
import re
import sys

ATTRS = ['Strength', 'Intelligence', 'Agility', 'Constitution', 'Willpower', 'Charisma']
CAPTAINS = ['1000', '1001', '1002', '1003', '1004', '1005']   # node name suffixes: one variant per captain
MAIN_CHARACTER = 1000
MAX_STAT_LEVEL = 99


def main():
    args = sys.argv[1:]
    build = ''
    if '--build' in args:
        i = args.index('--build')
        build = args[i + 1]
        del args[i:i + 2]
    if len(args) != 2:
        sys.exit('usage: gen_leveldata.py <dump_dir> <out.cs> [--build <id>]')
    dump, out = args
    sys.stdout.reconfigure(encoding='utf-8')

    def table(name):
        with open(os.path.join(dump, name + '.txt'), 'rb') as f:
            return json.loads(f.read().decode('utf-8-sig'))

    upgrade = collections.defaultdict(dict)
    for r in table('tbcharacterupgrade'):
        upgrade[r['CharacterID']][r['Lv']] = r
    growth = {r['ID']: r for r in table('tbcharactergrowth')}

    def attributes(char_id, lv):
        rows = upgrade.get(char_id)
        if not rows:
            return None
        if lv in rows:
            return [int(rows[lv][a]) for a in ATTRS]
        if 1 not in rows:
            return None
        g = growth.get(char_id) or growth.get(0)
        if g is None:
            return None
        return [int(rows[1][a] + (lv - 1) * g[a]) for a in ATTRS]

    # The main character also gets attribute points on a level up; one point is +1 to an
    # attribute of the player's choice (CharacterInfo.AddPoint).
    main_growth = growth.get(MAIN_CHARACTER) or growth.get(0) or {}
    points = main_growth.get('AttributePoint', 0)
    main_totals = []
    for lv in range(1, MAX_STAT_LEVEL + 1):
        main_totals.append(sum(attributes(MAIN_CHARACTER, lv)) + int((lv - 1) * points))

    def stat_level(total):
        for i, t in enumerate(main_totals):
            if t >= total:
                return i + 1
        return MAX_STAT_LEVEL

    # ---- battles
    battles = {}
    for r in table('tbbattle'):
        enemies = []
        for k in ('Pos1', 'Pos2', 'Pos3', 'Pos4'):
            v = (r.get(k) or '').strip()
            m = re.fullmatch(r'(\d+)-(\d+)', v)
            if not m:
                continue
            cid, lv = int(m.group(1)), int(m.group(2))
            a = attributes(cid, lv)
            enemies.append((lv, stat_level(sum(a)) if a else 0))
        if enemies:
            battles[r['ID']] = enemies
    predefined = {r['ID']: r['BattleID'] for r in table('tbbattlepredefined')}

    # ---- dialogue scripts
    nodes = {}
    for name in sorted(os.listdir(dump)):
        if name.startswith(('tb', 'config_')):
            continue
        try:
            with open(os.path.join(dump, name), 'rb') as f:
                text = f.read().decode('utf-8-sig')
        except (UnicodeDecodeError, OSError):
            continue
        if 'title:' not in text:
            continue
        for m in re.finditer(r'(?ms)^title:[ \t]*(\S+)[^\n]*\n(.*?)^---[ \t]*\r?$(.*?)^===[ \t]*\r?$', text):
            nodes[m.group(1)] = re.sub(r'//[^\n]*', '', m.group(3))

    def commands(body):
        return [(m.group(1), m.group(2).split()) for m in re.finditer(r'<<\s*([A-Za-z_]\w*)([^>]*)>>', body)]

    def with_captains(name):
        return [name] + [name + '_' + c for c in CAPTAINS]

    # 'plain' is filled for a story that was followed to its end without meeting anything that
    # starts a fight: 'tower' for the endless tower, 'none' for a story with no battle at all.
    # A story with a jump to a node that does not exist, or with a battle command that could
    # not be read, stays unknown.
    def reach(starts, plain=None):
        seen, queue, found_battles, found_levels = set(), list(starts), set(), set()
        first, unknown, tower, fights, real = set(starts), False, False, False, 0
        while queue:
            n = queue.pop(0)
            if n in seen:
                continue
            seen.add(n)
            if n not in nodes:
                if n not in first:
                    unknown = True
                continue
            real += 1
            for cmd, a in commands(nodes[n]):
                if cmd.startswith('tower_'):
                    tower = True
                if cmd in ('start_battle', 'start_predefined_battle', 'start_level'):
                    fights = True
                if not a:
                    continue
                if cmd in ('jump', 'detour', 'add_event_trigger'):
                    queue.append(a[0])
                elif cmd == 'start_battle' and a[0].isdigit():
                    found_battles.add(int(a[0]))
                elif cmd == 'start_predefined_battle' and a[0].isdigit():
                    b = predefined.get(int(a[0]))
                    if b:
                        found_battles.add(b)
                elif cmd == 'start_level' and a[0].isdigit():
                    found_levels.add(int(a[0]))
        if plain is not None and real and not unknown and not fights:
            plain.append('tower' if tower else 'none')
        return found_battles, found_levels

    # ---- exploration levels
    steps = table('tblevelstep')
    cards = table('tblevelrandomcard')
    levels = {}
    level_names = {}
    for lv in table('tblevel'):
        lid = lv['ID']
        level_names[lid] = lv['Name']
        own = [s for s in steps if s['LevelID'] == lid]
        starts = []
        for s in own:
            if s['DialogueID']:
                starts += with_captains(s['DialogueID'])
        if any(s['Type'] in ('Random', 'Pool') for s in own):
            for c in cards:
                starts += with_captains(c['DialogueID'])
        for p in (lv.get('Pool') or '').split(','):
            if p.strip():
                starts += with_captains(p.strip())
        found, _ = reach(starts)
        found = sorted(b for b in found if b in battles)
        if found:
            levels[lid] = found

    # ---- map events
    events, event_levels, event_rows = {}, {}, {}
    no_battle, towers = [], []
    for e in table('tbmapevent'):
        event_rows[e['ID']] = e
        if not e['DialogID']:
            continue
        plain = []
        found, lv = reach(with_captains(e['DialogID']), plain)
        if (e.get('OtherInfo') or '').strip().isdigit() and e['MapEventType'] == 'Discovery':
            lv.add(int(e['OtherInfo']))
        found = sorted(b for b in found if b in battles)
        lv = sorted(l for l in lv if l in levels)
        if found:
            events[e['ID']] = found
        if lv:
            event_levels[e['ID']] = lv
        if not found and not lv and plain and e['MapEventType'] != 'Dispatch':
            (towers if plain[0] == 'tower' else no_battle).append(e['ID'])

    # ---- report
    def summary(ids):
        lvs = [lv for b in ids for lv, _ in battles[b]]
        st = [s for b in ids for _, s in battles[b] if s]
        return 'Lv %d-%d, stat level %s' % (min(lvs), max(lvs), max(st) if st else '?')

    print('battles: %d, events with battles: %d, events with exploration: %d, levels: %d' %
          (len(battles), len(events), len(event_levels), len(levels)))
    for lid, ids in sorted(levels.items()):
        print('  level %d %s: %s  %s' % (lid, level_names[lid], summary(ids), ids))
    for eid in sorted(set(events) | set(event_levels)):
        e = event_rows[eid]
        parts = []
        if eid in events:
            parts.append('battles ' + summary(events[eid]))
        for l in event_levels.get(eid, []):
            parts.append('exploration %d %s' % (l, summary(levels[l])))
        print('  event %d %-9s %-9s %s: %s' % (eid, e['MapEventType'], e['Difficulty'], e['Title'], '; '.join(parts)))
    for eid in sorted(event_rows):
        if eid in events or eid in event_levels:
            continue
        e = event_rows[eid]
        kind = 'tower' if eid in towers else 'no battle' if eid in no_battle else 'nothing shown'
        print('  event %d %-9s %-9s %s: %s' % (eid, e['MapEventType'], e['Difficulty'], e['Title'], kind))

    # ---- C#
    def rows(d, flat):
        lines = []
        for k in sorted(d):
            lines.append('            new int[] { %s },' % ', '.join(str(x) for x in [k] + flat(d[k])))
        return '\n'.join(lines)

    src = '''// Generated by tools/gen_leveldata.py from the game's data%s. Do not edit by hand.
namespace Nonand2DialogKeys
{
    internal static partial class LevelData
    {
        public const string GameBuild = "%s";

        // battle id, then for every enemy: level, stat level (0 = unknown)
        static readonly int[][] BattleRows =
        {
%s
        };

        // map event id, then the battles its story can start
        static readonly int[][] EventBattleRows =
        {
%s
        };

        // map event id, then the exploration levels its story can start
        static readonly int[][] EventLevelRows =
        {
%s
        };

        // exploration level id, then the battles that can happen in it
        static readonly int[][] LevelBattleRows =
        {
%s
        };

        // map events whose whole story was followed and has no battle
        static readonly int[] EventNoBattleIds = { %s };

        // map events that lead into the tower (enemy level = floor number)
        static readonly int[] EventTowerIds = { %s };
    }
}
''' % (' (Steam build ' + build + ')' if build else '', build,
       rows(battles, lambda v: [x for pair in v for x in pair]),
       rows(events, list), rows(event_levels, list), rows(levels, list),
       ', '.join(str(x) for x in sorted(no_battle)), ', '.join(str(x) for x in sorted(towers)))
    with open(out, 'w', encoding='utf-8', newline='\r\n') as f:
        f.write(src)
    print('wrote', out)


main()
