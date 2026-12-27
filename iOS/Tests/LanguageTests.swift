import Foundation
@testable import Jarvis
import Testing

struct LanguageTests {
    private struct Catalog: Decodable {
        struct Entry: Decodable {
            struct Translation: Decodable {
                struct Unit: Decodable { var value: String }
                struct Several: Decodable { var values: [String] }
                var stringUnit: Unit?
                var stringSet: Several?
                var texts: [String] { stringUnit.map { [$0.value] } ?? stringSet?.values ?? [] }
            }
            var shouldTranslate: Bool?
            var localizations: [String: Translation]?
        }
        var strings: [String: Entry]
    }

    @Test(arguments: ["Shared/Localizable", "App/InfoPlist", "App/AppShortcuts"]) func everyTextIsThereInChineseWithTheSamePlacesToFillIn(_ name: String) throws {
        let file = URL(filePath: #filePath).deletingLastPathComponent().deletingLastPathComponent().appending(path: name + ".xcstrings")
        let places = { (text: String) in text.matches(of: /%(\d\$)?@|\$\{\w+\}|\]\([^)]+\)/).map { $0.output.0.replacing(/\d\$/, with: "") }.sorted() }
        for (key, entry) in try JSONDecoder().decode(Catalog.self, from: Data(contentsOf: file)).strings where entry.shouldTranslate != false {
            let english = entry.localizations?["en"]?.texts ?? [key], chinese = entry.localizations?["zh-Hans"]?.texts ?? []
            #expect(!chinese.isEmpty, "\(key)")
            for text in chinese { #expect(places(text) == places(english[0]), "\(key)") }
        }
    }

    @Test func theLanguageIsThatOfTheReplyAndEnglishIfTheMacDoesNotSay() throws {
        func lang(_ field: String) throws -> Lang { try JSONDecoder().decode(MacState.self, from: Data(#"{"seq":1,"phase":"idle"\#(field)}"#.utf8)).lang }
        #expect(try lang(#","lang":"zh""#) == .zh)
        for other in [#","lang":"en""#, "", #","lang":null"#, #","lang":"fr""#, #","lang":7"#] { #expect(try lang(other) == .en, "\(other)") }
    }

    @Test func tellsWhichVoiceASentenceNeeds() {
        for chinese in ["已停止。", "打开 Chrome", "OK，好了"] { #expect(Lang.written(chinese) == .zh, "\(chinese)") }
        for english in ["Stopped.", "“Café” — done…", "", "12:30"] { #expect(Lang.written(english) == .en, "\(english)") }
    }

    @Test func onlyClearChineseWordsCountAsYesOrNo() {
        for yes in ["是", "是的", "好", "好的", "可以", "确认", "同意", "继续", "发送", "批准", "好的。", " 可 以 ！", "“确认”"] { #expect(yesOrNo(yes) == true, "\(yes)") }
        for no in ["不", "不是", "不要", "不行", "不可以", "取消", "算了", "别发", "停", "停下", "停止", "停一下", "不要！", "不，可以", "停。"] { #expect(yesOrNo(no) == false, "\(no)") }
        for other in ["不好的", "好像不对", "可以但是换个标题", "可以，但是…", "可以吗", "是不是", "好的好的", "确认一下", "不同意", "不确认", "不发送", "先别发送", "继续说", "好吧", "发送给小王", "是，不要", "嗯", "。"] {
            #expect(yesOrNo(other) == nil, "\(other)")
        }
    }

    @Test func saysRepliesAndQuestionsInTheMacsLanguage() {
        var narrator = Narrator()
        _ = narrator.next(MacState(seq: 1))
        narrator.sent()
        let confirm = Confirm(id: "c1", what: "把这封邮件发给小王。")
        #expect(narrator.next(MacState(seq: 2, phase: .confirming, reply: "可以继续吗？", confirm: confirm, speech: "q1", lang: .zh)) == Line(text: "把这封邮件发给小王？请说“可以”或“取消”。", speech: "q1", lang: .zh))
        #expect(narrator.next(MacState(seq: 3, reply: "已发送。", lang: .zh)) == Line(text: "已发送。", lang: .zh))
        narrator.sent()
        #expect(narrator.next(MacState(seq: 4, phase: .error, label: "Claude isn't signed in.", lang: .zh)) == Line(text: "Claude isn't signed in."))   // labels are English
    }
}
