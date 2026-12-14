import Foundation

let state = -1
let maximum = 4
let result = switch state {
case -1: maximum - 1
case 0: 0
case 1: maximum + 1
default: fatalError("Invalid state")
}
if !(-4...4).contains(result) {
    FileHandle.standardError.write(Data("Overflow\n".utf8))
    exit(1)
}
print(result)
