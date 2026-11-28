// SPDX-License-Identifier: AGPL-3.0-only
using System.Collections.Generic;

namespace Xeno.Tests;

/// <summary>Learn target-cursor edges only from the public result of ordinary directional input.</summary>
public sealed class RouteTargetNavigation
{
    private readonly Dictionary<(int Target,int Direction),int> _edges=new();
    private int _from=-1,_direction=-1,_mask,_attempts;
    public void Reset(){_edges.Clear();_from=_direction=-1;_mask=_attempts=0;}
    public int Next(int current,int wanted,int mask)
    {
        if(_mask!=mask){Reset();_mask=mask;}
        if(current is <0 or >10 || wanted is <0 or >10 || (mask&(1<<current))==0 || (mask&(1<<wanted))==0)return -1;
        if(_from>=0)_edges[(_from,_direction)]=current;
        _from=_direction=-1;
        if(current==wanted || _attempts>=48)return -1;
        var first=new Dictionary<int,int>{{current,-1}};var queue=new Queue<int>();queue.Enqueue(current);
        int explore=-1;
        while(queue.Count>0)
        {
            int node=queue.Dequeue();
            for(int direction=0;direction<4;direction++)
            {
                if(!_edges.TryGetValue((node,direction),out int next))
                {if(explore<0)explore=node==current?direction:first[node];continue;}
                if((mask&(1<<next))==0 || first.ContainsKey(next))continue;
                int path=node==current?direction:first[node];
                if(next==wanted)return Remember(current,path);
                first[next]=path;queue.Enqueue(next);
            }
        }
        return explore<0?-1:Remember(current,explore);
    }
    private int Remember(int current,int direction){_from=current;_direction=direction;_attempts++;return direction;}
}
