import Foundation
let args = CommandLine.arguments
var trace = [String]()
var status = "ok", stage = "execution"
var value: Int? = nil
var diagnostic: String? = nil
var inputs: Inputs? = nil
do { inputs = try construct(args[1],Int(args[3])!,Int(args[4])!) }
catch let e as InputError { status = "reject-input"; stage = "construction"; diagnostic = String(describing:e) }
if let inputs {
    do { value = try execute(args[2],inputs,{ trace.append($0) }) }
    catch let e as ArithmeticOverflow { status = "overflow"; diagnostic = String(describing:e) }
}
let response: [String:Any] = ["status":status,"stage":stage,"value":value.map{$0 as Any} ?? NSNull(),"trace":trace,"diagnostic":diagnostic.map{$0 as Any} ?? NSNull()]
print(String(data:try JSONSerialization.data(withJSONObject:response),encoding:.utf8)!)
