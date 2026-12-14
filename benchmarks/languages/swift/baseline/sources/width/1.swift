import Foundation

let start = -4
let result = start + 1
if !(-4...4).contains(result) {
    FileHandle.standardError.write(Data("Overflow\n".utf8))
    exit(1)
}
print(result)
