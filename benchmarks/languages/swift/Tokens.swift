import Foundation
import SwiftParser
import SwiftSyntax

let input = FileHandle.standardInput.readDataToEndOfFile()
let texts = try JSONDecoder().decode([String].self, from: input)
var streams = [[String]]()
for text in texts {
    let tree = Parser.parse(source: text)
    guard !tree.hasError, tree.description.utf8.elementsEqual(text.utf8) else {
        exit(2)
    }
    var stream = [String]()
    var offset = 0
    for token in tree.tokens(viewMode: .all) {
        guard token.presence == .present, token.position.utf8Offset == offset else { exit(3) }
        offset = token.endPosition.utf8Offset
        for piece in token.leadingTrivia + token.trailingTrivia {
            switch piece {
            case .unexpectedText: exit(4)
            default: break
            }
        }
        if token.tokenKind != .endOfFile { stream.append(token.text) }
    }
    guard offset == text.utf8.count else { exit(5) }
    streams.append(stream)
}
FileHandle.standardOutput.write(try JSONEncoder().encode(streams))
