"""Exact, fail-closed edits to frozen sources; never edit originals."""
from pathlib import Path

NAMES = {'NC01':'wrapping addition','NC02':'saturating addition','NC03':'silent input clamping',
         'NC04':'eager branch evaluation','NC05':'repeated selected branch',
         'NC06':'consensus replaced by standard','NC07':'outer scope not restored'}


def replace(s, old, new):
    if s.count(old)!=1: raise ValueError(f'Expected one mutation anchor: {old!r}')
    return s.replace(old,new,1)


def comparator(lang, nc, s):
    r=lambda a,b: replace(s,a,b)
    if nc in ('NC01','NC02'):
        wrap=nc=='NC01'
        edits={
            'cpp': ('if(x < -4 || x > 4) throw ArithmeticOverflow("ti2 addition overflow");', 'x = ((x+4)%9+9)%9-4;' if wrap else 'x = std::clamp(x,-4,4);'),
            'rust': ('if (-4..=4).contains(&n) { Ok(Self(n)) } else { Err(ArithmeticOverflow) }','Ok(Self((n+4).rem_euclid(9)-4))' if wrap else 'Ok(Self(n.clamp(-4,4)))'),
            'swift': ('guard (-4...4).contains(n) else { throw ArithmeticOverflow.addition }\n        return try Ti2(n)', 'return try Ti2(((n+4)%9+9)%9-4)' if wrap else 'return try Ti2(min(4,max(-4,n)))'),
            'julia': ('-4 <= n <= 4 || throw(ArithmeticOverflow())\n    Ti2(n)', 'Ti2(mod(n+4,9)-4)' if wrap else 'Ti2(clamp(n,-4,4))'),
            'python': ("if not -4 <= n <= 4: raise ArithmeticOverflow('ti2 addition overflow')\n        return Ti2(n)", 'return Ti2((n+4)%9-4)' if wrap else 'return Ti2(min(4,max(-4,n)))')}
        return r(*edits[lang])
    if nc=='NC03':
        for d,name in [(1,'trit'),(4,'ti2')]:
            edits={
              'cpp':(f'if(x < -{d} || x > {d}) throw InputError("{name} out of range");', f'n = std::clamp(x,-{d},{d});'),
              'rust':(f'if (-{d}..={d}).contains(&n) {{ Ok(Self(n)) }} else {{ Err(InputError::{"Trit" if d==1 else "Ti2"}) }}',f'Ok(Self(n.clamp(-{d},{d})))'),
              'swift':(f'guard (-{d}...{d}).contains(n) else {{ throw InputError.{name} }}\n        value = n',f'value = min({d},max(-{d},n))'),
              'julia':(f'-{d} <= n <= {d} || throw(InputError(:{name}))\n        new(n)',f'new(clamp(n,-{d},{d}))'),
              'python':(f"if not -{d} <= n <= {d}: raise InputError('{name} out of range')\n        return super().__new__(cls, n)",f'return super().__new__(cls, min({d},max(-{d},n)))')}
            s=replace(s,*edits[lang])
        return s
    if nc in ('NC04','NC05'):
        eager=nc=='NC04'
        if lang=='cpp':
            old='''return s.value()<0 ? arm("negative",[&]{return start+Ti2(-1);}) :
           s.value()==0 ? arm("zero",[]{return Ti2(0);}) :
                          arm("positive",[&]{return start+Ti2(1);});'''
            new='''auto n=arm("negative",[&]{return start+Ti2(-1);});
    auto z=arm("zero",[]{return Ti2(0);});
    auto p=arm("positive",[&]{return start+Ti2(1);});
    return s.value()<0?n:s.value()==0?z:p;''' if eager else 'auto selected=[&]{ '+old+' };\n    selected(); return selected();'
        elif lang=='rust':
            old='''match s.0 {
        -1 => { mark("negative".into()); start.checked_add(Ti2(-1)) }
        0 => { mark("zero".into()); Ok(Ti2(0)) }
        1 => { mark("positive".into()); start.checked_add(Ti2(1)) }
        _ => unreachable!(),
    }'''
            new='''mark("negative".into()); let n=start.checked_add(Ti2(-1))?;
    mark("zero".into()); let z=Ti2(0);
    mark("positive".into()); let p=start.checked_add(Ti2(1))?;
    Ok(match s.0 { -1=>n, 0=>z, 1=>p, _=>unreachable!() })''' if eager else 'let mut selected=|| { '+old+' };\n    selected()?; selected()'
        elif lang=='swift':
            old='''switch s.value {
    case -1: mark("negative"); return try start + Ti2(-1)
    case 0: mark("zero"); return try Ti2(0)
    default: mark("positive"); return try start + Ti2(1)
    }'''
            new='''mark("negative"); let n = try start + Ti2(-1)
    mark("zero"); let z = try Ti2(0)
    mark("positive"); let p = try start + Ti2(1)
    return s.value < 0 ? n : s.value == 0 ? z : p''' if eager else 'func selected() throws -> Ti2 { '+old+' }\n    _ = try selected(); return try selected()'
        elif lang=='julia':
            old='''if s.value == -1
        mark("negative")
        start + Ti2(-1)
    elseif s.value == 0
        mark("zero")
        Ti2(0)
    else
        mark("positive")
        start + Ti2(1)
    end'''
            new='''mark("negative"); n = start + Ti2(-1)
    mark("zero"); z = Ti2(0)
    mark("positive"); p = start + Ti2(1)
    s.value < 0 ? n : s.value == 0 ? z : p''' if eager else 'function selected()\n        '+old+'\n    end\n    selected(); selected()'
        elif lang=='python':
            old="""return (arm('negative', lambda: start + Ti2(-1)) if s < 0 else
            arm('zero', lambda: Ti2(0)) if s == 0 else
            arm('positive', lambda: start + Ti2(1)))"""
            new="""n = arm('negative', lambda: start + Ti2(-1))
    z = arm('zero', lambda: Ti2(0))
    p = arm('positive', lambda: start + Ti2(1))
    return n if s < 0 else z if s == 0 else p""" if eager else 'def selected():\n        '+old.replace('\n','\n    ')+'\n    selected()\n    return selected()'
        return r(old,new)
    if nc=='NC06':
        edits={'cpp':('return a.value()==b.value()?a:Trit(0);','return standard(a,b);'),
               'rust':('if a.0 == b.0 { a } else { Trit(0) }','standard(a,b)'),
               'swift':('a.value == b.value ? a : try Trit(0)','standard(a,b)'),
               'julia':('consensus(a::Trit, b::Trit) = a.value == b.value ? a : Trit(0)','consensus(a::Trit, b::Trit) = standard(a,b)'),
               'python':('def consensus(a, b): return a if a == b else Trit(0)','def consensus(a, b): return standard(a,b)')}
        return r(*edits[lang])
    if nc=='NC07':
        edits={'cpp':('observe(policy); }\n    observe(policy);','observe(policy); }\n    observe(consensus);'),
               'rust':('observe(policy);\n    }\n    observe(policy);','observe(policy);\n    }\n    observe(consensus);'),
               'swift':('try observe(policy)\n    }\n    try observe(policy)','try observe(policy)\n    }\n    try observe(consensus)'),
               'julia':('observe(policy)\n    end\n    observe(policy)','observe(policy)\n    end\n    observe(consensus)'),
               'python':('inner(consensus)\n    emit(policy(a, b))','inner(consensus)\n    emit(consensus(a, b))')}
        return r(*edits[lang])
    raise ValueError(nc)


def triad(nc, name, s):
    if nc in ('NC01','NC02') and name=='B01-add.triad':
        # All intermediate results fit ti<2>; avoid unsupported casts or wider literals.
        pos='(a - 4) + ((b - 4) - 1)' if nc=='NC01' else '4'
        neg='(a + 4) + ((b + 4) + 1)' if nc=='NC01' else '-4'
        return replace(s,'    return a + b;',f'''    if b > 0 {{ if a > 4 - b {{ return {pos}; }} }}
    if b < 0 {{ if a < -4 - b {{ return {neg}; }} }}
    return a + b;''')
    if nc=='NC03' and name=='RuntimeBoundary.cs':
        for typ,raw in [('firstType','first'),('secondType','second')]:
            old=f'TirValue.Create({typ}, {raw})'
            d=f'({typ} == TirType.Trit ? 1 : 4)'
            s=replace(s,old,f'TirValue.Create({typ}, BigInteger.Min({d}, BigInteger.Max(-{d}, {raw})))')
        return s
    if nc in ('NC04','NC05') and name in ('B02-select.triad','B02-trace.triad'):
        arms=('start - 1','0','start + 1') if name=='B02-select.triad' else ('negative(start)','zero()','positive(start)')
        expr='s : '+' : '.join(arms)
        if nc=='NC04':
            body='\n'.join(f'    let {v}: ti<2> = {a};' for v,a in zip(('n','z','p'),arms))+'\n    return s : n : z : p;'
        else:
            body=f'    let ignored: ti<2> = {expr};\n    return {expr};'
        return replace(s,f'    return {expr};',body)
    if nc=='NC06' and name.startswith('B03-'):
        # Within the overridden operator, use explicit comparison, not recursive &.
        return replace(s,'        if a == b { return a; }\n        return 0;', '        if a < b { return a; }\n        return b;')
    if nc=='NC07' and name=='B03-scope.triad':
        return replace(s,'    }\n    print(a & b);\n}', '    }\n    @algebra(Consensus) { print(a & b); }\n}')
    return s
