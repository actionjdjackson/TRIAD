# Use Julia's bundled frontend. Hex framing preserves source bytes across lines.
const JS = Base.JuliaSyntax
for line in eachline(stdin)
    source = String(hex2bytes(line))
    JS.parseall(JS.SyntaxNode, source)
    parts = String[]
    tokens = String[]
    for token in JS.Tokenize.tokenize(source)
        kind = string(JS.kind(token))
        text = JS.Tokenize.untokenize(token, source)
        push!(parts, text)
        startswith(kind, "Error") && error("Invalid token")
        if kind in ("Whitespace", "NewlineWs", "Comment", "EndMarker") || isempty(text)
            continue
        end
        push!(tokens, bytes2hex(codeunits(text)))
    end
    join(parts) == source || error("Incomplete JuliaSyntax stream")
    println(join(tokens, " "))
end
