"""Offline acceptance tests of the generated album. Uses installed Chrome or Edge."""

import argparse
import json
from pathlib import Path

from playwright.sync_api import expect, sync_playwright


def run(root, dest, channel):
    dest.mkdir(parents=True, exist_ok=True)
    records = []
    errors = []
    with sync_playwright() as pw:
        browser = pw.chromium.launch(channel=channel, headless=True)

        def check_viewport(width, height):
            links = set()

            def check_link(rel):
                target = (root / rel).resolve()
                assert (
                    target.is_relative_to(root)
                    and target.is_file()
                    and target.stat().st_size > 0
                ), rel
                links.add(rel)

            p = browser.new_page(
                viewport={"width": width, "height": height}, offline=True
            )
            p.set_default_timeout(6000)
            p.on("pageerror", lambda e: errors.append(str(e)))
            cancelled = []

            def failed(req):
                if req.failure == "net::ERR_ABORTED" and req.resource_type in (
                    "image",
                    "media",
                ):
                    cancelled.append(req.resource_type)
                else:
                    errors.append(f"{req.url} {req.failure}")

            p.on("requestfailed", failed)
            p.goto((root / "index.html").as_uri())

            def item(name):
                return p.locator("#" + name)

            def click(name):
                item(name).click()

            def controls():
                if not item("episodes").is_visible():
                    click("mobile")

            def pick(n):
                controls()
                p.locator(".episode").nth(n).click()

            def screenshot(tag):
                p.screenshot(path=str(dest / f"{width}-{tag}.png"), full_page=True)
                assert p.evaluate("document.documentElement.scrollWidth <= innerWidth")

            def loaded():
                p.wait_for_function(
                    "[...document.querySelectorAll('.pane:not([hidden]) img')].every(i=>i.complete&&i.naturalWidth)"
                )

            # Every path used dynamically as well as static links in the actual page.
            for rel in p.evaluate("""() => [...document.links].map(x=>x.getAttribute('href')).filter(Boolean)
                   .concat(data.series.flatMap(s=>[s.journal,s.video,...s.frames.flatMap(f=>f.shots.map(t=>t.png))]))"""):
                check_link(rel)
            # Rapid scrubbing may abort a pending request. Independently decode all
            # pictures to completion in the browser, including any such request.
            decoded = p.evaluate("""async () => {
                const shots=data.series.flatMap(s=>s.frames.flatMap(f=>f.shots));
                for (let i=0;i<shots.length;i+=4) {
                    await Promise.all(shots.slice(i,i+4).map(async s=>{
                        const img=new Image();
                        img.src=s.png;
                        await img.decode();
                        if(img.naturalWidth!==s.width || img.naturalHeight!==s.height) throw Error(s.png);
                    }));
                }
                return shots.length;
            }""")
            count = p.evaluate("data.series.length")
            full = p.evaluate(
                "data.series.map(s=>s.name).join(',')==='mixed,08-both,direct-blade' && data.series.every(s=>s.frames.some(f=>f.shots.length>5))"
            )
            if not full:
                for n in range(count):
                    pick(n)
                    loaded()
                    click("movie")
                    click("play")
                    p.wait_for_function(
                        "document.querySelector('video').currentTime > .1"
                    )
                    click("play")
                    click("nearest")
                    loaded()
                records.append(
                    {
                        "browser": browser.version,
                        "width": width,
                        "height": height,
                        "videos": count,
                        "links": len(links),
                        "decoded": decoded,
                        "cancelledRequests": len(cancelled),
                        "offline": True,
                        "errors": list(errors),
                    }
                )
                p.close()
                return
            expect(item("case")).to_have_text("mixed")
            loaded()
            screenshot("initial")
            if p.evaluate("data.v1.length"):
                click("external")
                expect(item("v1")).to_be_visible()
                expect(item("v1").locator("table a")).to_have_count(12)
                expect(item("v1")).to_contain_text("не привязаны к PNG")
                assert (
                    item("v1")
                    .locator(".scroll")
                    .evaluate("el=>el.scrollWidth===el.clientWidth")
                )
                screenshot("v1")
                click("close")
            click("quality")
            expect(item("logs")).to_contain_text("rest")
            expect(item("logs")).to_contain_text("Detached #1")
            expect(item("logs")).to_contain_text("Collected #2")
            if p.evaluate("data.menu.length"):
                expect(item("logs")).to_contain_text("Layout refusal")
            screenshot("quality")
            click("close")
            controls()
            for field in (
                "tool",
                "kind",
                "zone",
                "side",
                "part",
                "run",
                "event",
                "status",
            ):
                box = item(field)
                options = box.locator("option").evaluate_all(
                    "opts=>opts.map(o=>o.value)"
                )
                for opt in options[1:]:
                    box.select_option(value=opt)
                    if opt not in ("reject", "issue"):
                        expect(item("a")).to_be_visible()
                        loaded()
                    else:
                        expect(item("info")).to_be_visible()
                    box.select_option(value="")
            item("query").fill("7")
            expect(item("facts")).to_contain_text("7 / 0")
            item("query").fill("V1-08")
            expect(item("case")).to_have_text("08-both")
            item("query").fill("zzzzz")
            expect(item("info")).to_be_visible()
            click("reset")
            pick(0)
            for field in ("angle", "light", "level", "scale"):
                box = item(field)
                for opt in box.locator("option").evaluate_all("os=>os.map(o=>o.value)"):
                    box.select_option(value=opt)
                    loaded()
            item("scale").select_option("macro")
            item("angle").select_option("60")
            item("light").select_option("grey")
            item("level").select_option("low")
            item("compare").select_option("pair")
            loaded()
            expect(item("b")).to_be_visible()
            item("pair").select_option(index=0)
            screenshot("compare")
            click("one")
            assert item("a").locator("img").evaluate("i=>i.width===i.naturalWidth")
            click("plus")
            assert item("a").locator("img").evaluate("i=>i.width>i.naturalWidth")
            click("minus")
            click("fit")
            click("full")
            p.wait_for_function("document.fullscreenElement!==null")
            click("full")
            p.wait_for_function("document.fullscreenElement===null")
            item("compare").select_option("prev")
            expect(item("b")).to_be_visible()
            item("compare").select_option("next")
            expect(item("b")).to_be_visible()
            item("compare").select_option("")
            before = item("number").inner_text()
            click("next")
            assert item("number").inner_text() != before
            p.keyboard.press("ArrowLeft")
            expect(item("number")).to_have_text(before)
            click("prev")
            item("scrub").press("End")
            expect(item("next")).to_be_disabled()
            item("seek").fill("5.8")
            click("go")
            expect(item("linkage")).to_contain_text("AccessConfirmed")
            click("next")
            click("angles")
            expect(item("angle")).to_be_enabled()
            for n in range(3):
                pick(n)
                check_link(item("journal").get_attribute("href"))
                for button in p.locator("#events button").all():
                    button.click()
                    loaded()
                    check_link(item("original").get_attribute("href"))
                    expect(item("linkage")).to_contain_text(
                        "#" + button.inner_text().split("#")[1].split()[0]
                    )
                click("movie")
                p.locator("#events button").first.click()
                film = item("film")
                p.wait_for_function("document.querySelector('video').readyState>=2")
                assert film.evaluate("v=>v.videoHeight>v.videoWidth&&v.duration>0")
                time = float(p.locator("#events time").first.inner_text())
                assert abs(film.evaluate("v=>v.currentTime") - time) < 0.001
                film.evaluate("v=>v.currentTime=0")
                p.wait_for_function(
                    "document.querySelector('video').currentTime===0&&!document.querySelector('video').seeking"
                )
                for rate in ("0.25", "1", "1.5", "2", "0.5"):
                    item("rate").select_option(rate)
                    assert film.evaluate("v=>v.playbackRate") == float(rate)
                p.locator("#events button").first.click()
                click("play")
                p.wait_for_function(
                    "t=>document.querySelector('video').currentTime>t+.1", arg=time
                )
                click("play")
                assert film.evaluate("v=>v.paused&&v.playbackRate===0.5")
                if n == 2:
                    screenshot("film")
                click("nearest")
                expect(item("stageName")).to_contain_text("от видео")
                loaded()
                if n == 2:
                    expect(item("linkage")).to_be_attached()
                    p.locator("#events button").first.click()
                    assert item("linkage").inner_text().count("#") == 3
                    controls()
                    item("status").select_option("hidden")
                    expect(item("facts")).to_contain_text("Скрыто")
                    item("parts").locator("button").click()
                    expect(item("facts")).to_contain_text("Меш")
            records.append(
                {
                    "browser": browser.version,
                    "width": width,
                    "height": height,
                    "videos": 3,
                    "controls": True,
                    "events": True,
                    "links": len(links),
                    "decoded": decoded,
                    "cancelledRequests": len(cancelled),
                    "offline": True,
                    "errors": list(errors),
                }
            )
            p.close()

        for viewport in [(1440, 960), (390, 844)]:
            check_viewport(*viewport)
        browser.close()
    (dest / "browser.json").write_text(json.dumps(records, indent=2), encoding="utf-8")
    print(records)
    assert not errors, errors[:5]


if __name__ == "__main__":
    arg = argparse.ArgumentParser()
    arg.add_argument("out", type=Path)
    arg.add_argument("--dest", type=Path)
    arg.add_argument("--channel", default="chrome")
    args = arg.parse_args()
    run(args.out.resolve(), args.dest or args.out / "validation", args.channel)
