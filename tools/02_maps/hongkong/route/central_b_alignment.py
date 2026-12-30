from pathlib import Path
import numpy as np, shapely as g, json,struct
from scipy.ndimage import gaussian_filter1d
from scipy.spatial import cKDTree
p=Path('logs/hk-landmark-prep');r=p/'central-b/assets/models/hongkong/routes'
x=np.loadtxt(p/'central-b-xy.csv',delimiter=',');n=len(x);s,w,lanes=np.loadtxt(r/'night-road.csv',delimiter=',').T
structures=np.loadtxt(r/'central-structures.csv',delimiter=',',usecols=(0,1,2));base=np.ones(n,bool)
for a,b,h in structures:
 base&=(s<a-24)|(s>b+24)
 if h<0:
  t=np.clip(np.maximum(a-s,s-b)/85,0,1);half=5.25 if b-a<500 else 5.5 if a>15000 else 3.65
  w=half+(w-half)*t*t*(3-2*t)
def right(pts):
 t=np.roll(pts,-1,0)-np.roll(pts,1,0);t/=np.linalg.norm(t,axis=1)[:,None];return t[:,::-1]*[1,-1]
def audit(pts):
 edges=np.concatenate([pts+right(pts)*(w+.65)[:,None]*side for side in [-1,1]])
 lines=g.linestrings(np.stack([edges,np.roll(edges.reshape(2,n,2),-1,1).reshape(-1,2)],axis=1));tree=g.STRtree(lines)
 i,j=tree.query(lines,predicate='crosses');print('at',np.round(s[i%n]).astype(int)[:14]);return len(i)//2
print('raw crossings',audit(x))
for sigma in [3]:
 y=gaussian_filter1d(x,sigma,axis=0,mode='wrap')
 for station,sigma2 in [(782,5),(3510,7.5),(3844,5),(4018,5),(9024,6.25)]:
  blend=np.clip((65-np.abs(s-station))/31,0,1)[:,None]
  y+=blend*(gaussian_filter1d(x,sigma2,axis=0,mode='wrap')-y)
 v=right(y)
 print(sigma,audit(y),np.max(np.linalg.norm(y-x,axis=1)))
 if not audit(y):break

for sign in [-1,1]:
 edge=y+sign*v*(w+.65)[:,None];lines=g.linestrings(np.stack([edge,np.roll(edge,-1,0)],axis=1));i,j=g.STRtree(lines).query(lines,predicate='crosses');print('same side',s[i]);assert not any(abs(s[i]-s[j])<300)
np.savetxt(r/'road-centres.csv',y,fmt='%.5f',delimiter=',')
# A planted median needs another same-name one-way carriageway travelling in the opposite direction.
records=json.loads((p/'route_proposals/road_extract.json').read_bytes())['records']
segments=json.loads((p/'route_proposals/proposal_B_segments.json').read_bytes());names=np.array([seg['name'] for seg in segments])[np.searchsorted([a['end_m'] for a in segments],s).clip(0,len(segments)-1)]
other=[a for a in records if a[2]!='-99' and a[4]==0 and a[5] in (1,3) and a[0] not in {b['route_id'] for b in segments}]
roadlines=[g.LineString(a[6]) for a in other];idx=g.STRtree(roadlines);js=np.loadtxt(r/'junctions.csv');med=[];rd=cKDTree(y)
for i in np.flatnonzero(base)[::3]:
 if min(abs(js-s[i]))<19 or 'TUNNEL' in names[i] or 'CROSSING' in names[i]:continue
 q=g.Point(y[i]);t=v[i]*[1,-1];t=t[::-1]
 for j in idx.query(q,predicate='dwithin',distance=21):
  if other[j][2]!=names[i]:continue
  line=roadlines[j];d=line.project(q)
  if d<4 or d>line.length-4:continue
  u=np.array(line.interpolate(d+3).coords[0])-line.interpolate(d-3).coords[0]
  if (t@u if other[j][5]==1 else -abs(t@u))> -5.7:continue
  dist=q.distance(line);gap=dist-w[i]-3.3
  if not 3.2<gap<11:continue
  side=np.sign((np.array(line.interpolate(d).coords[0])-y[i])@v[i]);pos=y[i]+side*v[i]*(w[i]+gap*.5)
  if rd.query(pos)[0]<w[i]+1.9:continue
  if any(roadlines[k].distance(g.Point(pos))<4.5 for k in idx.query(g.Point(pos),predicate='dwithin',distance=4.6)):continue
  med.append([*pos,np.arctan2(t[0],t[1]),s[i],gap]);break
med=[a for i,a in enumerate(med) if (i and a[3]-med[i-1][3]<7) or (i<len(med)-1 and med[i+1][3]-a[3]<7)]

# Link landings along their axes to surviving street facades only.
blocks=[];mask=(r/'street-visible.bin').read_bytes()
with (r/'night-district.bin').open('rb') as f:
 f.read(8)
 for enabled in mask:
  h,_,_,_,k=struct.unpack('<ffBBH',f.read(12));pts=np.fromfile(f,'<f4',k*2).reshape(-1,2)
  if enabled and h>13:blocks.append(g.Polygon(pts).buffer(0))
idx=g.STRtree(blocks)
med=[m for m in med if len(idx.query(g.Point(m[:2]),predicate='dwithin',distance=3.7))==0]
print('median',len(med));np.savetxt(r/'medians.csv',med,fmt='%.5f',delimiter=',')
links=[];stairs=np.loadtxt(r/'footbridge-stairs.csv',delimiter=',')[:,2:4]
for row in np.loadtxt(r/'footbridges.csv',delimiter=','):
 for a,b in [row[:4].reshape(2,2),row[:4].reshape(2,2)[::-1]]:
  if min(np.linalg.norm(stairs-a,axis=1))<.01:continue
  unit=(a-b)/np.linalg.norm(a-b);ray=g.LineString([a,a+unit*16]);hits=idx.query(ray,predicate='intersects')
  if not len(hits):continue
  d=min(g.Point(a).distance(ray.intersection(blocks[j])) for j in hits)
  if d<1:continue
  end=a+unit*d
  if rd.query(end)[0]<rd.query(a)[0]-1:continue
  side=unit[::-1]*[1,-1];wall=blocks[min(hits,key=lambda j:g.Point(a).distance(ray.intersection(blocks[j])))]
  depths=[]
  for offset in np.linspace(-1.85,1.85,17):
   start=a+side*offset;cut=wall.intersection(g.LineString([start,start+unit*24]))
   if cut.is_empty:break
   depths.append(cut.distance(g.Point(start)))
  if len(depths)==17:links.append([*a,*end,row[4],min(depths),max(depths)])
print('links',len(links));np.savetxt(r/'bridge-links.csv',links,fmt='%.5f',delimiter=',')
# Sample unoccluded approaches to the upper facade, including side views.
from central_b import manifest,primary,skyline
higher=[];bounds=[]
with (r/'night-district.bin').open('rb') as f:
 f.read(8)
 for enabled in mask:
  h,_,_,_,k=struct.unpack('<ffBBH',f.read(12));pts=np.fromfile(f,'<f4',k*2).reshape(-1,2)
  if enabled and h>3:bounds.append(g.Polygon(pts).buffer(0));higher.append(h+4.78)
for obj in json.loads((p/'kowloon_key_to_model_id.json').read_bytes())['kowloon']['records']:
 if obj['top_m']>10 and obj['model_id'] not in {m['id'] for m in manifest['models']}:bounds.append(g.box(*obj['xz_bounds']));higher.append(obj['top_m'])
for obj in manifest['models']:
 x0,_,z0,x1,top,z1=obj['local_bounds'];bounds.append(g.box(x0,z0,x1,z1));higher.append(top)
idx=g.STRtree(bounds);views=[]
for key,id in [*primary.items(),('standard_chartered','B344201571001063A0'),*((m['id'],m['id']) for m in skyline)]:
 x0,bottom,z0,x1,top,z1=next(m['local_bounds'] for m in manifest['models'] if m['id']==id)
 target=np.array([(x0+x1)/2,(z0+z1)/2]);distance=np.linalg.norm(y-target,axis=1);forward=v[:,::-1]*[-1,1];cos=((target-y)*forward).sum(1)/distance
 score=distance*.001+(1-cos)*1.5+abs(np.arctan2(.68*top,distance)-.33)*.8
 options=np.where(base & (distance>32) & (distance<max(590,top*4.7)))[0][::3]
 best=100;choice=None
 for i in options[np.argsort(score[options])[:120]]:
  start=g.Point(y[i]);ray=g.LineString([y[i],target]);minHeight=0
  for j in idx.query(ray,predicate='intersects'):
   part=bounds[j];dd=part.intersection(ray).distance(start)
   if part.covers(g.Point(target)) or dd>distance[i]-9:continue
   minHeight=max(minHeight,(higher[j]-8)*distance[i]/max(3,dd)+8)
  cost=score[i]+max(0,minHeight/top-.28)*2
  if cost<best:best=cost;choice=(i,minHeight/top)
 if choice is None:continue
 i,ratio=choice;views.append([key,round(s[i]),*target,round(top*.65,1),round(distance[i]),round(np.degrees(np.arccos(cos[i]))),round(ratio,2)])
print('views',len(views));import csv
with (r/'harbour-views.csv').open('w',newline='') as f:csv.writer(f).writerows(views)
