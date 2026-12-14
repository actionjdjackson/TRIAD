let direction = -1
let level = switch direction {
case -1: 7
case 0: 8
case 1: 9
default: fatalError("Invalid direction")
}
print(level)
