using System.Collections.Generic;
using System.Numerics;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;

namespace Maps;

// A plugin's markers on the game's map or minimap. They're appended after the game's own so aetherytes and the rest stay,
// and the game rebuilds the list when the map opens or changes, so callers put them back once they're not Intact.
internal sealed unsafe class MapMarkerList(bool mini)
{
    private readonly HashSet<uint> icons = [];
    private int start = -1;
    private int count;

    // Whether the markers are still where we put them. Markers after them are fine: requiring ours to stay last would have
    // two plugins sharing a map re-adding theirs in turn, every frame.
    public bool Intact(AgentMap* agent)
    {
        if (start < 0 || Total(agent) < start + count)
            return false;
        for (var i = start; i < start + count; i++)
        {
            if (!icons.Contains(IconAt(agent, i)))
                return false;
        }
        return true;
    }

    public void Set(AgentMap* agent, IEnumerable<(Vector3 At, uint Icon)> markers)
    {
        Clear(agent);
        start = Total(agent);
        foreach (var (at, icon) in markers)
        {
            // The lists are shared with the game's markers and are fixed-size, so a long list can be cut short.
            if (!(mini ? agent->AddMiniMapMarker(at, icon) : agent->AddMapMarker(at, icon)))
                break;
            icons.Add(icon);
            count++;
        }
    }

    // The game can add its own markers after ours, so ours are taken out wherever they are, not just from the end.
    public void Clear(AgentMap* agent)
    {
        if (start >= 0)
        {
            var total = Total(agent);
            var kept = 0;
            for (var i = 0; i < total; i++)
            {
                if (i >= start && icons.Contains(IconAt(agent, i)))
                    continue;
                if (kept != i)
                {
                    if (mini)
                        agent->MiniMapMarkers[kept] = agent->MiniMapMarkers[i];
                    else
                        agent->MapMarkers[kept] = agent->MapMarkers[i];
                }
                kept++;
            }
            if (mini)
                agent->MiniMapMarkerCount = (byte)kept;
            else
                agent->MapMarkerCount = (byte)kept;
        }
        icons.Clear();
        start = -1;
        count = 0;
    }

    private int Total(AgentMap* agent) => mini ? agent->MiniMapMarkerCount : agent->MapMarkerCount;

    private uint IconAt(AgentMap* agent, int i) =>
        mini ? agent->MiniMapMarkers[i].MapMarker.IconId : agent->MapMarkers[i].MapMarker.IconId;
}
