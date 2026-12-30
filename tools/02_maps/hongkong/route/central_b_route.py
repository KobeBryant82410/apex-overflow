"""Compile the audited Central route and remove promoted buildings from KHK2."""
from central_b import skyline, prep, stage, source, r, proposal, primary
import csv, json, struct, sys, itertools
import numpy as np
import shapely as g
from scipy.ndimage import gaussian_filter1d
from scipy.spatial import cKDTree
sys.path.insert(0,str(prep/'scripts'))
from design_routes import interpolate, turn_audit
import audit_kowloon_coverage as coverage


def layers():
    coverage.ROUTES=source/'routes'
    for layer in ('kowloon','interiors'):
        deleted=[]
        with (r/(layer+'.bin')).open('wb') as out:
            out.seek(12)
            count=cells=0
            for cell,parts in itertools.groupby(coverage.walk_layer(layer),lambda item:item[0]['cell']):
                group=[]
                for rec,v,t in parts:
                    x,z=v[:,::2].mean(0)
                    promoted=any(rec['seed']==int(primary[name][1:11])%65521 and np.hypot(x-a,z-b)<80
                                 for name,a,b in [('langham_place',403,-981),('m_plus',-559,1009)])
                    podium=any(rec['seed']==seed and np.hypot(x-a,z-b)<150 for seed,a,b in
                               [(13302,417,-911),(33048,-926,952),(3214,-579,972)])
                    upgrade=any(rec['seed']==int(m['id'][1:11])%65521 and np.hypot(x-int(m['id'][1:6])+35000,z+int(m['id'][6:11])-19000)<100 for m in skyline)
                    if promoted or podium or upgrade or (rec['seed']==31967 and abs(x)>700000):
                        deleted.append(rec)
                    else: group.append((rec,v,t))
                if not group: continue
                count+=len(group)
                cells+=1
                out.write(struct.pack('<i',len(group)))
                faces=[]
                offset=0
                for rec,v,t in group:
                    out.write(struct.pack('<iiff',len(v),rec['key'],v[:,1].min(),v[:,1].max()))
                    faces.append(t+offset)
                    offset+=len(v)
                out.write(struct.pack('<ii',offset,sum(t.size for t in faces)))
                np.vstack([v for _,v,_ in group]).astype('<f4').tofile(out)
                np.vstack(faces).astype('<i4').tofile(out)
            out.seek(0)
            out.write(struct.pack('<4sii',b'KHK2',cells,count))
        print(layer,count,'excluded',[(d['cell'],d['part'],d['seed']) for d in deleted])
        (prep/('central-b-'+layer+'.json')).write_text(json.dumps(deleted,indent=2))
    coverage.ROUTES=r
    coverage.ASSETS=stage
    for name in ('kowloon','interiors'):
        for rec,v,t in coverage.walk_layer(name):
            assert abs(v).max()<20000


def route():
    raw=np.loadtxt(proposal/'proposal_B_path.csv',delimiter=',')
    line=g.LineString(np.vstack([raw,raw[0]]))
    assert line.is_ring and abs(line.length-20790.214)<.1
    s=np.linspace(0,line.length,round(line.length/2),endpoint=False)
    points=interpolate(line,s)
    segments=json.loads((proposal/'proposal_B_segments.json').read_bytes())
    structures=[]
    for level,group in itertools.groupby(segments,lambda row:row['level']):
        data=list(group)
        if not level: continue
        start,end=data[0]['start_m'],data[-1]['end_m']
        structures.append((start,end,level))
    assert len(structures)==9
    names=['中环下穿道','菲林明道','海底隧道','梳士巴利道','九龙公园径','加士居道天桥','雅翔道','西区海底隧道','中环连接桥']
    with (r/'central-structures.csv').open('w',newline='',encoding='utf8') as f:
        for (start,end,level),name in zip(structures,names):
            # TD gives levels only. These are designed profiles, not surveyed elevations.
            rise=5.8 if level>0 else (-23 if end-start>1000 else -4.5)
            ramp=min((end-start)/2,400 if rise==-23 else 105)
            csv.writer(f).writerow([start,end,rise,ramp,name])
    with (proposal/'proposal_B_width.csv').open(encoding='utf-8-sig') as f: rows=list(csv.DictReader(f))
    ends=np.array([float(row['end_m']) for row in rows])
    assert np.all(np.diff(ends)>0) and abs(ends[-1]-line.length)<.1
    w=np.array([float(row['half_width_m'] or 'nan') for row in rows])
    lanes=np.array([float(row['lanes'] or 'nan') for row in rows])
    known=np.isfinite(w)&np.isfinite(lanes)
    idx=ends.searchsorted(s,side='right')
    mid=(ends+np.r_[0,ends[:-1]])/2
    width=np.interp(mid,mid[known],w[known])[idx]
    width=gaussian_filter1d(width,5,mode='wrap')
    # Keep TD vertices intact. Give narrow streets a two-car passing envelope.
    width=np.maximum(5.25,width+np.clip(2.5-.28*width,.35,1.6))
    for a,b,rise in structures:
        if rise<0:
            blend=np.clip(1-np.maximum(a-s,s-b)/45,0,1)
            width-=blend*np.maximum(width-6.8,0)
    n=np.rint(np.interp(mid,mid[known],lanes[known])[idx]).astype(int)
    np.savetxt(r/'victoria-harbour.path',raw,fmt='%.3f,%.3f')
    np.savetxt(r/'night-road.csv',np.c_[s,width,n],fmt='%.5f,%.4f,%d')
    np.savetxt(prep/'central-b-xy.csv',points,fmt='%.5f,%.5f')
    tang=np.roll(points,-1,0)-np.roll(points,1,0)
    tang/=np.linalg.norm(tang,axis=1)[:,None]
    sites=[]
    for edge in segments:
        x=edge['start_m']
        if not edge['intersection_pair_to_next'] or x<90 or x>line.length-90: continue
        if any(a-50<x<b+50 for a,b,_ in structures): continue
        i=s.searchsorted(x)
        if tang[i-9]@tang[i+2]<.96 or np.ptp(width[i-9:i+2])>.7: continue
        if not sites or x-sites[-1]>106: sites.append(round(x)-10)
    np.savetxt(r/'junctions.csv',sites,fmt='%d')
    targets=json.loads((prep/'targets.json').read_bytes())
    dist={t['key']:round(line.distance(g.Point(t['local_x'],t['local_z'])),2) for t in targets}
    report=dict(length=line.length,**turn_audit(line),distances=dist,junctions=sites,structures=structures,
                missing_width_m=sum(np.diff(np.r_[0,ends])[~known]),unconfirmed_pairs=[x['route_id'] for x in segments if not x['intersection_pair_to_next']])
    print(report,flush=True)
    assert len(dist)==20 and max(dist.values())<350 and report['sharp_turns_gt70']==6
    (prep/'central-b-report.json').write_text(json.dumps(report,indent=2))

if __name__=='__main__':
    route()
    layers()
