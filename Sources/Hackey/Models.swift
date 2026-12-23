import ApplicationServices
import Foundation

struct HintTarget {
    let id = UUID()
    let axElement: AXUIElement
    let point: CGPoint
    let title: String
    let role: String
    let label: String
    var elementFrame: CGRect? = nil
}

extension HintTarget: @unchecked Sendable {}
