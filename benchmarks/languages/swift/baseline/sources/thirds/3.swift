import Foundation

let part = 1
let denominator = 3
let numerator = part + part + part
if numerator % denominator == 0 {
    print(numerator / denominator)
} else {
    let value = Double(numerator) / Double(denominator)
    print(String(format: "%.10f", value))
}
