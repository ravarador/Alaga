using Alaga.Data.Entities;
using Alaga.Data.Rules;
using Alaga.Ratios;
using Alaga.Shared.Classroom;
using Bunit.TestDoubles;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;

namespace Alaga.UnitTests;

/// <summary>
/// Milestone 1.2, task 5: the room screen against a store that answers as the test says, so
/// "Saving…", "Not saved yet", a refusal and a locked tablet can each be seen.
/// </summary>
public class RoomScreenTests : BunitContext
{
    private static readonly GuardRules Ontario = GuardRuleBook.ToGuardRules(OntarioRules.Pack2015, OntarioRules.Ratios2015);
    private static readonly ClassroomRoom BusyBees = new(Guid.NewGuid(), "Busy Bees", AgeGroup.Toddler, 15);
    private static readonly ClassroomRoom TinySteps = new(Guid.NewGuid(), "Tiny Steps", AgeGroup.Infant, 10);
    private static readonly ClassroomStaff Grace = new(Guid.NewGuid(), "Grace Mensah", AdultKind.Employee, true);
    private static readonly PickupPerson Ana = new(Guid.NewGuid(), "Ana Santos", "Mother", PickupStatus.MayPickUp, Phone: "416-555-0101", PhotoUrl: "app/photos/ana");
    private static readonly PickupPerson Ben = new(Guid.NewGuid(), "Ben Okafor", "Neighbour", PickupStatus.NotOnPickupList);
    private static readonly PickupPerson Daniel = new(Guid.NewGuid(), "Daniel Santos", "Father", PickupStatus.MayNotPickUp, Note: "Court order of March 3, 2026.");

    private static readonly List<ClassroomChild> Toddlers = Enumerable.Range(1, 7)
        .Select(i => new ClassroomChild(Guid.NewGuid(), $"Toddler {i}", BusyBees.Id, new DateOnly(2025, 4, i),
            i == 1 ? [new Alaga.Shared.Children.HealthBadge("Peanuts", true, "Allergy")] : [],
            Pickup: i == 1 ? [Ana, Ben, Daniel] : null, NoPhotos: i == 2))
        .ToList();

    private readonly ManualTime time = new(new DateTimeOffset(2026, 12, 4, 15, 0, 0, TimeSpan.Zero)); // 10:00 in Toronto
    private readonly FakeStore store = new();

    public RoomScreenTests()
    {
        store.Day = new ClassroomDay(
            Guid.NewGuid(), "Sunrise Main Street", new DateOnly(2026, 12, 4), "America/Toronto",
            new ProgramDay(new TimeOnly(7, 0), new TimeOnly(18, 0)),
            [BusyBees, TinySteps], Toddlers, [Grace], Ontario, Grace.Id, []);
        Services.AddSingleton<IClassroomStore>(store);
        Services.AddSingleton<TimeProvider>(time);
    }

    [Fact]
    public void SigningIn_ThenCheckingInFive_IsWithinRatio_AndTheSixthShowsTheWarning()
    {
        var screen = Render<RoomScreen>();
        Assert.Equal(["BusyBees0", "TinySteps0"], screen.FindAll("[data-testid=room-tab]").Select(t => Squash(t.TextContent)));
        Assert.Equal(Grace.Id.ToString(), screen.Find("#staff-sign-in").GetAttribute("value"));

        Button(screen, "Sign in to Busy Bees").Click();
        screen.WaitForAssertion(() => Assert.Single(screen.FindAll("[data-testid=staff-in-room]")));
        for (var i = 1; i <= 5; i++)
        {
            screen.Find($"button[aria-label='Check in Toddler {i}']").Click();
        }
        screen.WaitForAssertion(() => Assert.Equal("5 children here · 1 staff member counting · 1 needed", screen.Find("[data-testid=ratio-summary]").TextContent.Trim()));
        Assert.Empty(screen.FindAll("[data-testid=ratio-warning]"));
        Assert.Equal("Toddler ratio 1:5, groups of up to 15", screen.Find("[data-testid=ratio-rule]").TextContent);
        Assert.Equal(6, store.Saved.Count);

        screen.Find("button[aria-label='Check in Toddler 6']").Click();
        screen.WaitForAssertion(() => Assert.Contains(
            "Busy Bees needs 2 staff for 6 children; 1 signed in. O. Reg. 137/15, s. 8(1) and Schedule 1.",
            screen.Find("[data-testid=ratio-warning]").TextContent));
        Assert.Contains("Here since 10:00 AM", screen.FindAll("[data-testid=child-status]")[0].TextContent);
        Assert.Equal("⚠ Severe: Peanuts", Squash(screen.Find("[data-testid=health-badge]").TextContent, keepSpaces: true));
    }

    [Fact]
    public void AfterASignIn_TheStaffListOffersNobody_SoASecondTapSignsInNobodyElse()
    {
        var sam = new ClassroomStaff(Guid.NewGuid(), "Sam Rivera", AdultKind.Employee, true);
        store.Day = store.Day with { Staff = [Grace, sam] };
        var screen = Render<RoomScreen>();
        var chosen = () => screen.Find("#staff-sign-in").GetAttribute("value") ?? "";
        Assert.Equal(["Choose a person", "Grace Mensah", "Sam Rivera"], screen.FindAll("#staff-sign-in option").Select(o => o.TextContent));
        Assert.Equal(Grace.Id.ToString(), chosen());

        Button(screen, "Sign in to Busy Bees").Click();
        screen.WaitForAssertion(() => Assert.Single(store.Saved));
        Assert.Equal("", chosen());
        Button(screen, "Sign in to Busy Bees").Click();
        Assert.Equal(["Grace Mensah"], StaffInRoom(screen));

        // Sam unlocked nothing here, so is chosen by name. After that, nobody is offered again.
        screen.Find("#staff-sign-in").Change(sam.Id.ToString());
        Button(screen, "Sign in to Busy Bees").Click();
        screen.WaitForAssertion(() => Assert.Equal(["Grace Mensah", "Sam Rivera"], StaffInRoom(screen)));
        screen.Find("button[aria-label='Sign out Grace Mensah']").Click();
        screen.WaitForAssertion(() => Assert.Equal(["Sam Rivera"], StaffInRoom(screen)));
        Assert.Equal("", chosen());
        Assert.Equal(3, store.Saved.Count);

        // Opening another room offers the person who unlocked the tablet again.
        screen.FindAll("[data-testid=room-tab]")[1].Click();
        Assert.Equal(Grace.Id.ToString(), chosen());
    }

    [Fact]
    public async Task APersonChosen_StaysChosen_UntilTheySignInOnAnotherTablet()
    {
        var sam = new ClassroomStaff(Guid.NewGuid(), "Sam Rivera", AdultKind.Employee, true);
        store.Day = store.Day with { Staff = [Grace, sam] };
        var screen = Render<RoomScreen>();
        screen.Find("#staff-sign-in").Change(sam.Id.ToString());

        await store.ChangedElsewhereAsync(new ClassroomEntry(Guid.NewGuid(), AttendanceKind.ChildCheckedIn, time.GetUtcNow(), ChildId: Toddlers[0].Id, RoomId: BusyBees.Id));
        screen.WaitForAssertion(() => Assert.Contains("Here since", screen.FindAll("[data-testid=child-status]")[0].TextContent, StringComparison.Ordinal));
        Assert.Equal(sam.Id.ToString(), screen.Find("#staff-sign-in").GetAttribute("value"));

        await store.ChangedElsewhereAsync(new ClassroomEntry(Guid.NewGuid(), AttendanceKind.StaffSignedIn, time.GetUtcNow(), StaffMemberId: sam.Id, RoomId: BusyBees.Id));
        screen.WaitForAssertion(() => Assert.Equal(["Sam Rivera"], StaffInRoom(screen)));
        Assert.Equal("", screen.Find("#staff-sign-in").GetAttribute("value") ?? "");
        Button(screen, "Sign in to Busy Bees").Click();
        Assert.Empty(store.Saved);
    }

    private static IEnumerable<string> StaffInRoom(IRenderedComponent<RoomScreen> screen) =>
        screen.FindAll("[data-testid=staff-in-room] > span:first-child").Select(s => s.TextContent);

    [Fact]
    public void ASecondSleepCheckAtOnce_IsTheSameCheck_ButNotALaterOne_OrOneAfterTheClockWentBack()
    {
        store.Day = store.Day with { Rooms = [BusyBees with { SleepCheckMinutes = 15 }, TinySteps] };
        var screen = Render<RoomScreen>();
        screen.Find("button[aria-label='Check in Toddler 1']").Click();
        screen.Find("input[aria-label='Select Toddler 1']").Change(true);
        Button(screen, "Add to the report of selected").Click();
        screen.Find("#bulk-kind").Change("Nap");
        screen.Find("#bulk-asleep").Change("09:50");
        Button(screen, "Save").Click();
        var check = () => screen.Find("button[aria-label='Sleep check for Toddler 1']").Click();
        var checks = () => store.SavedReports.Count(e => e.Kind == ReportEntryKind.SleepCheck);

        check();
        time.Advance(TimeSpan.FromSeconds(2));
        check();
        screen.WaitForAssertion(() => Assert.Equal(1, checks()));

        time.Advance(TimeSpan.FromSeconds(10));
        check();
        screen.WaitForAssertion(() => Assert.Equal(2, checks()));

        // The device's clock was ahead and is put right: a check made now is a new one.
        time.Advance(TimeSpan.FromMinutes(-5));
        check();
        screen.WaitForAssertion(() => Assert.Equal(3, checks()));
    }

    [Fact]
    public void AnAlbertaRoom_ShowsItsAgesAndRatio_InItsOwnWords()
    {
        // Alberta plan, task 3: "19 months to under 3 years" doesn't go before "ratio", and preschool care has no maximum group.
        var bears = new ClassroomRoom(Guid.NewGuid(), "Bears", AgeGroup.DayCare19MonthsTo2Years, 12);
        var foxes = new ClassroomRoom(Guid.NewGuid(), "Foxes", AgeGroup.PreschoolCare3YearsAndOlder, 24);
        store.Day = store.Day! with
        {
            TimeZoneId = "America/Edmonton",
            Rooms = [bears, foxes],
            Children = [],
            Rules = GuardRuleBook.ToGuardRules(AlbertaRules.Pack2021, AlbertaRules.Ratios2021),
        };
        var screen = Render<RoomScreen>();

        Assert.Equal("19 months to under 3 years: ratio 1:6, groups of up to 12", screen.Find("[data-testid=ratio-rule]").TextContent);
        screen.FindAll("[data-testid=room-tab]")[1].Click();
        screen.WaitForAssertion(() => Assert.Equal("Preschool care, 3 years and older: ratio 1:12", screen.Find("[data-testid=ratio-rule]").TextContent));
    }

    [Fact]
    public void AnAlbertaRoomAtRest_ShowsItsRestRatio_InBothLanguages()
    {
        // Alberta plan, task 4: 10:00 in Toronto is 9:00 in Calgary, inside the room's rest period.
        var maples = new ClassroomRoom(Guid.NewGuid(), "Maples", AgeGroup.DayCare3Years, 16, new RestPeriod(new TimeOnly(8, 30), 60));
        store.Day = store.Day! with
        {
            TimeZoneId = "America/Edmonton",
            Rooms = [maples],
            Children = [],
            Rules = GuardRuleBook.ToGuardRules(AlbertaRules.Pack2021, AlbertaRules.Ratios2021),
        };

        Assert.Equal("3 to under 4 years: rest ratio 1:16 until 9:30 AM, groups of up to 16", Render<RoomScreen>().Find("[data-testid=ratio-rule]").TextContent);
        Assert.Equal("3 à moins de 4 ans : ratio de repos 1:16 jusqu'à 9 h 30, groupes d'au plus 16",
            Alaga.Web.Localization.Languages.In("fr", () => Render<RoomScreen>().Find("[data-testid=ratio-rule]").TextContent));
    }

    [Fact]
    public void AnEntryShowsSaving_ThenNotSavedYet_ThenNothingOnceSaved()
    {
        var answer = new TaskCompletionSource<ClassroomSaveResult>();
        store.Next = _ => answer.Task;
        var screen = Render<RoomScreen>();

        screen.Find("button[aria-label='Check in Toddler 1']").Click();
        var row = screen.FindAll("[data-testid=child-row]")[0];
        Assert.Equal("Saving…", screen.Find("[data-testid=saving]").TextContent);
        // It counts already: the child is in the room.
        Assert.Equal("1", screen.FindAll("[data-testid=room-count]")[0].TextContent);

        time.Advance(TimeSpan.FromSeconds(3));
        time.Tick();
        screen.WaitForAssertion(() => Assert.Equal(
            "Not saved yet: waiting for the connection", screen.Find("[data-testid=not-saved]").TextContent));

        answer.SetResult(ClassroomSaveResult.Ok);
        screen.WaitForAssertion(() => Assert.Empty(screen.FindAll("[data-testid=not-saved], [data-testid=saving]")));
        Assert.Single(store.Saved);
    }

    [Fact]
    public void WhenSendingFails_TheEntryWaits_AndIsSentAgainInOrderLater()
    {
        store.Next = _ => throw new HttpRequestException("No connection");
        var screen = Render<RoomScreen>();

        screen.Find("button[aria-label='Check in Toddler 1']").Click();
        screen.Find("button[aria-label='Check in Toddler 2']").Click();
        screen.WaitForAssertion(() => Assert.Equal(2, screen.FindAll("[data-testid=not-saved]").Count));
        Assert.Empty(store.Saved);

        store.Next = null;
        time.Advance(RoomScreen.RetryAfter);
        time.Tick();
        screen.WaitForAssertion(() => Assert.Empty(screen.FindAll("[data-testid=not-saved]")));
        Assert.Equal([Toddlers[0].Id, Toddlers[1].Id], store.Saved.Select(e => e.ChildId!.Value));
        // The entry keeps the time it was made, not the time it was finally sent.
        Assert.All(store.Saved, e => Assert.Equal(new DateTimeOffset(2026, 12, 4, 15, 0, 0, TimeSpan.Zero), e.OccurredAtUtc));
    }

    [Fact]
    public void ARefusedEntry_SaysWhy_AndStopsCounting()
    {
        store.Next = _ => Task.FromResult(ClassroomSaveResult.Refuse("That child isn't at this centre."));
        var screen = Render<RoomScreen>();

        screen.Find("button[aria-label='Check in Toddler 1']").Click();

        screen.WaitForAssertion(() => Assert.Equal(
            "Not saved: Toddler 1 checked in to Busy Bees. That child isn't at this centre.",
            screen.Find("[data-testid=entry-refused] span").TextContent));
        Assert.Equal("0", screen.FindAll("[data-testid=room-count]")[0].TextContent);
        Assert.Equal("Not here yet", screen.FindAll("[data-testid=child-status]")[0].TextContent);
        screen.Find("[data-testid=entry-refused] button").Click();
        Assert.Empty(screen.FindAll("[data-testid=entry-refused]"));
    }

    [Fact]
    public void GroupActions_MarkSeveralAbsent_AndMoveAChild()
    {
        var screen = Render<RoomScreen>();
        for (var i = 1; i <= 5; i++)
        {
            screen.Find($"input[aria-label='Select Toddler {i}']").Change(true);
        }
        Assert.Equal("5 selected", screen.Find("[data-testid=selected-count]").TextContent);
        screen.Find("#absent-reason").Change("Flu going around");
        Button(screen, "Mark selected absent").Click();
        screen.WaitForAssertion(() => Assert.Equal("Marked absent: 5 children.", screen.Find("[data-testid=room-message]").TextContent));
        Assert.Equal(5, screen.FindAll("[data-testid=child-status]").Count(s => s.TextContent == "Absent today"));
        Assert.All(store.Saved, e => Assert.Equal(("Flu going around", AttendanceKind.ChildAbsent), (e.Note, e.Kind)));

        screen.Find("button[aria-label='Check in Toddler 6']").Click();
        screen.Find("input[aria-label='Select Toddler 6']").Change(true);
        screen.Find("input[aria-label='Select Toddler 7']").Change(true);
        screen.Find("#move-to").Change(TinySteps.Id.ToString());
        Button(screen, "Move selected").Click();
        screen.WaitForAssertion(() => Assert.Equal(
            "Moved to Tiny Steps: 1 child. 1 child was not checked in, so not moved.", screen.Find("[data-testid=room-message]").TextContent));
        Assert.Equal(["BusyBees0", "TinySteps1,overratio"], screen.FindAll("[data-testid=room-tab]").Select(t => Squash(t.TextContent)));
        Assert.Contains(screen.FindAll("[data-testid=child-status]"), s => s.TextContent == "In Tiny Steps since 10:00 AM");
    }

    [Fact]
    public void AFormForTheSelected_TakesTheScreenToIt_WhenItsButtonOpensIt()
    {
        // The buttons stay on top while the list moves, and the form opens above the list.
        var screen = Render<RoomScreen>();
        screen.Find("button[aria-label='Check in Toddler 1']").Click();
        screen.Find("input[aria-label='Select Toddler 1']").Change(true);
        var opened = 0;
        foreach (var (button, form) in new[]
        {
            ("Add to the report of selected", "report-form"), ("Add a photo of selected", "photo-form"), ("Log an observation of selected", "tablet-observation-form"),
            ("Add to the report of selected", "report-form"),
        })
        {
            Button(screen, button).Click();
            JSInterop.VerifyFocusAsyncInvoke(++opened);
            Assert.Equal(button, screen.Find("[data-testid=form-heading]").TextContent);
            // One at a time: the form before it has closed.
            Assert.Equal([form], screen.FindAll("[data-testid=report-form], [data-testid=photo-form], [data-testid=tablet-observation-form]").Select(f => f.GetAttribute("data-testid")));
            Assert.Equal(button, Assert.Single(screen.FindAll(".group-actions [aria-expanded=true]")).TextContent);
        }

        // Selecting somebody else shows the form again, while whoever does it is looking at the list.
        screen.Find("input[aria-label='Select Toddler 1']").Change(false);
        Assert.Empty(screen.FindAll("[data-testid=report-form], [data-testid=form-heading]"));
        screen.Find("input[aria-label='Select Toddler 2']").Change(true);
        Assert.Single(screen.FindAll("[data-testid=report-form]"));
        JSInterop.VerifyFocusAsyncInvoke(opened);

        Button(screen, "Add to the report of selected").Click();
        Assert.Empty(screen.FindAll("[data-testid=report-form], [data-testid=form-heading]"));
        JSInterop.VerifyFocusAsyncInvoke(opened);
    }

    [Fact]
    public void TheButtonsForTheSelected_StayOnTop_ButNotOverAnOpenPlanOrForm()
    {
        // What each class does is in RoomScreen.razor.css, and GroupActionsScreenTests sees it in a browser.
        store.Day = WithPlans(store.Day);
        var screen = Render<RoomScreen>();
        string[] Classes() => [.. screen.Find("[data-testid=group-actions]").ClassList.Order(StringComparer.Ordinal)];
        string[] Buttons() => [.. screen.FindAll("[data-testid=group-actions] button").Select(b => b.TextContent)];
        Assert.Equal(["group-actions", "none"], Classes());
        // All there from the start, so that they push nothing down once somebody is selected.
        var buttons = Buttons();
        Assert.Equal(
            [
                "Check in selected", "Add to the report of selected", "Add a photo of selected", "Log an observation of selected", "Mark selected absent",
                "Move selected",
            ],
            buttons);
        Assert.All(screen.FindAll("[data-testid=group-actions] button"), b => Assert.True(b.HasAttribute("disabled")));

        screen.Find("input[aria-label='Select Toddler 1']").Change(true);
        Assert.Equal(["group-actions"], Classes());
        Assert.Equal(buttons, Buttons());
        Assert.All(screen.FindAll("[data-testid=group-actions] button"), b => Assert.False(b.HasAttribute("disabled")));

        screen.Find("button[aria-label='Plan for Toddler 1']").Click();
        Assert.Equal(["group-actions", "still"], Classes());
        Button(screen, "Close").Click();
        Assert.Equal(["group-actions"], Classes());
        Button(screen, "Log an observation of selected").Click();
        Assert.Equal(["group-actions", "still"], Classes());
        Button(screen, "Log an observation of selected").Click();
        Assert.Equal(["group-actions"], Classes());
    }

    [Fact]
    public void WhatCameOfAButton_IsStillSaid_WhenTheLastChildHasLeftTheRoom()
    {
        var baby = new ClassroomChild(Guid.NewGuid(), "Baby Reyes", TinySteps.Id, new DateOnly(2026, 3, 1), []);
        store.Day = store.Day with { Children = [baby] };
        var screen = Render<RoomScreen>();
        void Move(ClassroomRoom from, ClassroomRoom to)
        {
            screen.FindAll("[data-testid=room-tab]").Single(t => t.TextContent.Contains(from.Name)).Click();
            screen.Find("input[aria-label='Select Baby Reyes']").Change(true);
            screen.Find("#move-to").Change(to.Id.ToString());
            Button(screen, "Move selected").Click();
        }

        screen.FindAll("[data-testid=room-tab]").Single(t => t.TextContent.Contains("Tiny Steps")).Click();
        screen.Find("button[aria-label='Check in Baby Reyes']").Click();
        Move(TinySteps, BusyBees);
        Move(BusyBees, TinySteps);

        screen.WaitForAssertion(() => Assert.Equal("No children belong to Busy Bees.", screen.Find("[data-testid=no-children]").TextContent));
        Assert.Equal("Moved to Tiny Steps: 1 child.", screen.Find("[data-testid=room-message]").TextContent);

        // It is over the end of the list, so it can be put away.
        screen.Find("[data-testid=room-said] button").Click();
        Assert.Empty(screen.FindAll("[data-testid=room-said]"));
    }

    [Fact]
    public async Task AnEntryFromAnotherTablet_ShowsWithoutATap_AndTheScreenStopsWatchingWhenClosed()
    {
        var screen = Render<RoomScreen>();
        Assert.Single(store.Watchers);

        await store.ChangedElsewhereAsync(new ClassroomEntry(
            Guid.NewGuid(), AttendanceKind.ChildCheckedIn, time.GetUtcNow(), ChildId: Toddlers[2].Id, RoomId: BusyBees.Id));

        screen.WaitForAssertion(() => Assert.Equal("1", screen.FindAll("[data-testid=room-count]")[0].TextContent));
        Assert.Equal("Here since 10:00 AM", screen.FindAll("[data-testid=child-status]")[2].TextContent);

        await DisposeComponentsAsync();
        Assert.Empty(store.Watchers);
    }

    [Fact]
    public void AChildWithoutPhotoConsent_IsMarkedNoPhotos()
    {
        // Milestone 1.4, task 1: staff see who to keep out of photos.
        var screen = Render<RoomScreen>();
        var rows = screen.FindAll("[data-testid=child-row]");

        Assert.Equal(["Toddler 2"], rows.Where(r => r.QuerySelector("[data-testid=no-photos]") is not null)
            .Select(r => r.QuerySelector("[data-testid=child-name]")!.TextContent));
    }

    [Fact]
    public void APhotoOfSelectedChildren_TagsThoseCheckedIn_WarnsAboutConsent_AndShowsInEachReport()
    {
        // Milestone 1.4, task 2. Toddler 2's family hasn't agreed to photos.
        var screen = Render<RoomScreen>();
        screen.Find("button[aria-label='Check in Toddler 1']").Click();
        screen.Find("button[aria-label='Check in Toddler 2']").Click();
        Assert.True(Button(screen, "Add a photo of selected").HasAttribute("disabled"));
        for (var i = 1; i <= 3; i++)
        {
            screen.Find($"input[aria-label='Select Toddler {i}']").Change(true);
        }
        Button(screen, "Add a photo of selected").Click();

        Assert.Equal("Toddler 1, Toddler 2", screen.Find("[data-testid=photo-children]").TextContent);
        Assert.Equal(
            "Toddler 2 has no photo consent: this photo won't be shared with any family. Take another without them if you want families to see it.",
            Squash(screen.Find("[data-testid=photo-no-consent]").TextContent, keepSpaces: true));
        Assert.Equal("Not in the photo, because not checked in today: Toddler 3.", screen.Find("[data-testid=photo-skipped]").TextContent);
        Assert.True(Button(screen, "Save the photo").HasAttribute("disabled"));

        var image = new byte[] { 0xFF, 0xD8, 0xFF, 0xD9 };
        screen.FindComponent<Microsoft.AspNetCore.Components.Forms.InputFile>().UploadFiles(InputFileContent.CreateFromBinary(image, "painting.jpg"));
        screen.WaitForAssertion(() => Assert.Equal("painting.jpg", screen.Find("[data-testid=photo-chosen]").TextContent));
        screen.Find("[data-testid=photo-form] input:not([type=file])").Change("  Painting with sponges ");
        Button(screen, "Save the photo").Click();

        screen.WaitForAssertion(() => Assert.Equal(
            "Photo saved for Toddler 1, Toddler 2. It isn't shared with families: Toddler 2 has no photo consent.",
            screen.Find("[data-testid=room-message]").TextContent.Trim()));
        var saved = Assert.Single(store.SavedPhotos);
        Assert.Equal(Toddlers.Take(2).Select(t => t.Id), saved.ChildIds);
        Assert.Equal(("Painting with sponges", BusyBees.Id, time.GetUtcNow()), (saved.Caption, saved.RoomId, saved.TakenAtUtc));
        Assert.Equal(image, saved.Image);
        Assert.Empty(screen.FindAll("[data-testid=photo-form]"));
        Assert.Empty(screen.FindAll("input[type=checkbox]:checked"));

        // In each child's report, with the other child named and the consent noted.
        screen.Find("button[aria-label='Report for Toddler 1']").Click();
        var photo = screen.Find("[data-testid=report-photo]");
        Assert.Equal("Painting with sponges (with Toddler 2)", photo.QuerySelector("[data-testid=report-photo-text]")!.TextContent);
        Assert.Equal("Not shared: no photo consent for Toddler 2", photo.QuerySelector("[data-testid=photo-not-shared]")!.TextContent);
        Assert.Equal($"app/photos/{saved.Id:N}", photo.QuerySelector("img")!.GetAttribute("src"));
        Assert.Empty(screen.FindAll("[data-testid=report-empty]"));

        // Taken by mistake: removed for everyone in it.
        screen.Find("button[aria-label='Remove the photo at 10:00 AM']").Click();
        Button(screen, "Yes, remove").Click();
        screen.WaitForAssertion(() => Assert.Equal("Photo removed.", screen.Find("[data-testid=room-message]").TextContent.Trim()));
        Assert.Empty(store.SavedPhotos);
        Assert.Empty(screen.FindAll("[data-testid=report-photo]"));
    }

    [Fact]
    public void AnObservationOfSelectedChildren_NeedsTextAndAFoundation_AndNoPhotoWhenOneIsntCheckedIn()
    {
        // Milestone 3.1, task 2. Toddler 3 isn't checked in, so no photo is offered.
        var screen = Render<RoomScreen>();
        screen.Find("button[aria-label='Check in Toddler 1']").Click();
        Assert.True(Button(screen, "Log an observation of selected").HasAttribute("disabled"));
        screen.Find("input[aria-label='Select Toddler 1']").Change(true);
        screen.Find("input[aria-label='Select Toddler 3']").Change(true);
        Button(screen, "Log an observation of selected").Click();

        var form = screen.Find("[data-testid=tablet-observation-form]");
        Assert.Equal("Toddler 1, Toddler 3", form.QuerySelector("[data-testid=tablet-observation-children]")!.TextContent);
        Assert.Equal("No photo: Toddler 3 isn't checked in today.", Squash(screen.Find("[data-testid=tablet-observation-no-photo]").TextContent, keepSpaces: true));
        Assert.Empty(screen.FindComponents<Microsoft.AspNetCore.Components.Forms.InputFile>());

        Button(screen, "Log the observation").Click();
        Assert.Equal(["Write what you saw.", "Choose at least one foundation it shows."],
            screen.FindAll("[data-testid=tablet-observation-problems] li").Select(li => li.TextContent));
        Assert.Empty(store.SavedObservations);

        screen.Find("#tablet-observation-text").Change("  Built a ramp together and rolled the cars down it. ");
        Checkbox(screen, "Engagement").Change(true);
        Checkbox(screen, "Expression").Change(true);
        Checkbox(screen, "Expression").Change(false);
        Checkbox(screen, "Belonging").Change(true);
        Checkbox(screen, "Share with the family").Change(true);
        Button(screen, "Log the observation").Click();

        screen.WaitForAssertion(() => Assert.Equal(
            "Observation logged for Toddler 1, Toddler 3. Shared with the family.", screen.Find("[data-testid=room-message]").TextContent.Trim()));
        var saved = Assert.Single(store.SavedObservations);
        Assert.Equal([Toddlers[0].Id, Toddlers[2].Id], saved.ChildIds);
        Assert.Equal("Built a ramp together and rolled the cars down it.", saved.Text);
        Assert.Equal(LearningFoundation.Belonging | LearningFoundation.Engagement, saved.Foundations);
        Assert.True(saved.SharedWithFamily);
        Assert.Equal(BusyBees.Id, saved.RoomId);
        Assert.Equal(time.GetUtcNow(), saved.ObservedAtUtc);
        Assert.Null(saved.Photo);
        Assert.Empty(screen.FindAll("[data-testid=tablet-observation-form]"));
        Assert.Empty(screen.FindAll("input[type=checkbox]:checked"));
    }

    [Fact]
    public void AnObservationWithANewPhoto_SendsThePhotoOfTheSameChildren_AndItIsInTheirReport()
    {
        // Toddler 2's family hasn't agreed to photos.
        var screen = Render<RoomScreen>();
        screen.Find("button[aria-label='Check in Toddler 1']").Click();
        screen.Find("button[aria-label='Check in Toddler 2']").Click();
        screen.Find("input[aria-label='Select Toddler 1']").Change(true);
        screen.Find("input[aria-label='Select Toddler 2']").Change(true);
        Button(screen, "Log an observation of selected").Click();

        var image = new byte[] { 0xFF, 0xD8, 0xFF, 0xD9 };
        screen.FindComponent<Microsoft.AspNetCore.Components.Forms.InputFile>().UploadFiles(InputFileContent.CreateFromBinary(image, "ramp.jpg"));
        screen.WaitForAssertion(() => Assert.Equal("ramp.jpg", screen.Find("[data-testid=tablet-observation-photo-chosen]").TextContent));
        Assert.Equal("Toddler 2 has no photo consent: the photo won't be shared with any family.",
            Squash(screen.Find("[data-testid=tablet-observation-no-consent]").TextContent, keepSpaces: true));
        screen.Find("#tablet-observation-text").Change("Counted the cars: one, two, three.");
        Checkbox(screen, "Engagement").Change(true);
        Button(screen, "Log the observation").Click();

        screen.WaitForAssertion(() => Assert.Equal(
            "Observation logged for Toddler 1, Toddler 2. The photo is in their report. It isn't shared with families: Toddler 2 has no photo consent.",
            screen.Find("[data-testid=room-message]").TextContent.Trim()));
        var saved = Assert.Single(store.SavedObservations);
        Assert.False(saved.SharedWithFamily);
        var photo = saved.Photo!;
        Assert.Equal(saved.ChildIds, photo.ChildIds);
        Assert.Equal(image, photo.Image);
        Assert.Equal(BusyBees.Id, photo.RoomId);
        Assert.Null(photo.Caption);

        screen.Find("button[aria-label='Report for Toddler 1']").Click();
        screen.WaitForAssertion(() => Assert.Single(screen.FindAll("[data-testid=report-photo]")));
    }

    [Fact]
    public void AnObservationTheServerRefuses_OrThatCantBeSent_SaysSo_AndKeepsWhatWasWritten()
    {
        var screen = Render<RoomScreen>();
        screen.Find("input[aria-label='Select Toddler 4']").Change(true);
        Button(screen, "Log an observation of selected").Click();
        screen.Find("#tablet-observation-text").Change("Sang the whole song.");
        Checkbox(screen, "Expression").Change(true);

        store.NextObservation = _ => Task.FromResult(ClassroomSaveResult.Refuse("A child in the observation isn't at this centre."));
        Button(screen, "Log the observation").Click();
        screen.WaitForAssertion(() => Assert.Equal(
            "The observation wasn't saved: A child in the observation isn't at this centre.", screen.Find("[data-testid=room-message]").TextContent.Trim()));
        Assert.Equal("Sang the whole song.", screen.Find("#tablet-observation-text").GetAttribute("value"));

        store.NextObservation = _ => throw new HttpRequestException("No connection");
        Button(screen, "Log the observation").Click();
        screen.WaitForAssertion(() => Assert.Equal(
            "The observation wasn't saved: no connection to the server. Observations need a connection; try again when it's back.",
            screen.Find("[data-testid=room-message]").TextContent.Trim()));
        Assert.Single(screen.FindAll("[data-testid=tablet-observation-form]"));
        Assert.Empty(store.SavedObservations);

        store.NextObservation = null;
        Button(screen, "Log the observation").Click();
        screen.WaitForAssertion(() => Assert.Single(store.SavedObservations));
    }

    /// <summary>The checkbox inside the label with this text.</summary>
    private static AngleSharp.Dom.IElement Checkbox(IRenderedComponent<RoomScreen> screen, string label) =>
        screen.FindAll("label.check").Single(l => l.TextContent.Trim() == label).QuerySelector("input[type=checkbox]")!;

    [Fact]
    public void FamiliesLikesAndComments_ShowUnderThePhoto_WithWhoseFamily()
    {
        // Milestone 1.4, task 4: staff see every family's likes and comments.
        var screen = Render<RoomScreen>();
        screen.Find("button[aria-label='Check in Toddler 1']").Click();
        screen.Find("button[aria-label='Check in Toddler 2']").Click();
        var photoId = Guid.NewGuid();
        store.SavedPhotos.Add(new ClassroomPhotoUpload(photoId, time.GetUtcNow(), BusyBees.Id, [Toddlers[0].Id, Toddlers[1].Id], "Painting", [0xFF, 0xD8]));
        store.Reactions.Add((photoId, new ClassroomPhotoReaction(Toddlers[0].Id, "Ana Santos", null, time.GetUtcNow().AddMinutes(1))));
        store.Reactions.Add((photoId, new ClassroomPhotoReaction(Toddlers[1].Id, "Tunde Okafor", "Lovely colours!", time.GetUtcNow().AddMinutes(2))));
        // A change comes in (a family liked it): the screen loads the day again.
        store.Watchers.Single()().GetAwaiter().GetResult();

        screen.Find("button[aria-label='Report for Toddler 1']").Click();
        screen.WaitForAssertion(() => Assert.Single(screen.FindAll("[data-testid=report-photo]")));
        Assert.Equal("♥ Ana Santos (Toddler 1's family) liked it", Squash(screen.Find("[data-testid=photo-like]").TextContent, keepSpaces: true));
        Assert.Equal("💬 Tunde Okafor (Toddler 2's family): Lovely colours!", Squash(screen.Find("[data-testid=photo-comment]").TextContent, keepSpaces: true));
    }

    [Fact]
    public void APhotoTheServerRefuses_OrThatCantBeSent_SaysSo_AndKeepsTheForm()
    {
        var screen = Render<RoomScreen>();
        screen.Find("button[aria-label='Check in Toddler 1']").Click();
        screen.Find("input[aria-label='Select Toddler 1']").Change(true);
        Button(screen, "Add a photo of selected").Click();
        screen.FindComponent<Microsoft.AspNetCore.Components.Forms.InputFile>().UploadFiles(InputFileContent.CreateFromBinary([1, 2, 3], "notes.jpg"));
        screen.WaitForAssertion(() => Assert.False(Button(screen, "Save the photo").HasAttribute("disabled")));

        store.NextPhoto = _ => Task.FromResult(ClassroomSaveResult.Refuse("Choose a JPEG, PNG or WebP photo."));
        Button(screen, "Save the photo").Click();
        screen.WaitForAssertion(() => Assert.Equal(
            "The photo wasn't saved: Choose a JPEG, PNG or WebP photo.", screen.Find("[data-testid=room-message]").TextContent.Trim()));
        Assert.Single(screen.FindAll("[data-testid=photo-form]"));

        store.NextPhoto = _ => throw new HttpRequestException("No connection");
        Button(screen, "Save the photo").Click();
        screen.WaitForAssertion(() => Assert.Equal(
            "The photo wasn't saved: no connection to the server. Photos need a connection; try again when it's back.",
            screen.Find("[data-testid=room-message]").TextContent.Trim()));
        Assert.Empty(store.SavedPhotos);
    }

    [Fact]
    public void AnUnconfirmedEntry_IsNamedForTheReconnectNotice()
    {
        store.Next = _ => new TaskCompletionSource<ClassroomSaveResult>().Task;
        var screen = Render<RoomScreen>();

        screen.Find("button[aria-label='Check in Toddler 1']").Click();
        Button(screen, "Sign in to Busy Bees").Click();

        Assert.Equal(
            ["Grace Mensah signed in to Busy Bees", "Toddler 1 checked in to Busy Bees"],
            screen.FindAll("[data-waiting]").Select(e => e.GetAttribute("data-waiting")));
    }

    [Fact]
    public void CheckingOut_ShowsThePickupList_BlocksTheRestrictedParent_AndReleasesToTheMother()
    {
        // 1.2 checklist: "Check a child out; the pickup list with photos appears, and the restricted guardian is blocked with an alert."
        var screen = Render<RoomScreen>();
        var row = () => screen.FindAll("[data-testid=child-row]")[0];
        Assert.Equal("⛔ May not pick up: Daniel Santos", Squash(row().QuerySelector("[data-testid=pickup-flag]")!.TextContent, keepSpaces: true));
        Assert.Empty(screen.FindAll("button[aria-label='Check out Toddler 1']"));
        screen.Find("button[aria-label='Check in Toddler 1']").Click();

        screen.Find("button[aria-label='Check out Toddler 1']").Click();
        Assert.Single(screen.FindAll("[data-testid=check-out]"));
        Assert.Equal(
            "⛔ Never release Toddler 1 to Daniel Santos (Father). Court order of March 3, 2026.",
            Squash(screen.Find("[data-testid=pickup-restricted]").TextContent, keepSpaces: true));
        Assert.Equal(["Ana Santos", "Ben Okafor", "Daniel Santos"], screen.FindAll("[data-testid=pickup-name]").Select(n => n.TextContent));
        Assert.Equal(["On the pickup list", "Not on the pickup list", "May not pick up"], screen.FindAll("[data-testid=pickup-status]").Select(n => n.TextContent));
        Assert.Equal("app/photos/ana", screen.Find("[data-testid=pickup-person] img").GetAttribute("src"));

        // Daniel has come: nothing is recorded and the alert says what to do.
        Button(screen, "Daniel Santos is here").Click();
        Assert.Equal(
            "Do not release Toddler 1 to Daniel Santos. Daniel Santos may not pick up Toddler 1: Court order of March 3, 2026. Keep Toddler 1 with you and tell the director now.",
            screen.Find("[data-testid=pickup-alert]").TextContent);
        Assert.Contains("blocked", screen.Find("[data-testid=pickup-alert]").ClassList);
        Button(screen, "Ben Okafor is here").Click();
        Assert.StartsWith("Ben Okafor isn't on Toddler 1's pickup list.", screen.Find("[data-testid=pickup-alert]").TextContent);
        Assert.DoesNotContain(store.Saved, e => e.Kind == AttendanceKind.ChildCheckedOut);

        // Ana has come: Toddler 1 goes home with her.
        screen.Find("button[aria-label='Release Toddler 1 to Ana Santos']").Click();
        screen.WaitForAssertion(() => Assert.Equal("Toddler 1 released to Ana Santos.", screen.Find("[data-testid=room-message]").TextContent));
        Assert.Empty(screen.FindAll("[data-testid=check-out]"));
        Assert.Equal("Gone home at 10:00 AM", screen.FindAll("[data-testid=child-status]")[0].TextContent);
        var checkOut = Assert.Single(store.Saved, e => e.Kind == AttendanceKind.ChildCheckedOut);
        Assert.Equal((Toddlers[0].Id, Ana.ContactId), (checkOut.ChildId!.Value, checkOut.PickedUpBy!.Value));
        Assert.Equal("0", screen.FindAll("[data-testid=room-count]")[0].TextContent);
    }

    [Fact]
    public void ACheckOutTheServerRefuses_SaysWhy_AndTheChildStaysIn()
    {
        var screen = Render<RoomScreen>();
        screen.Find("button[aria-label='Check in Toddler 1']").Click();
        store.Next = _ => Task.FromResult(ClassroomSaveResult.Refuse("Ana Santos may not pick up Toddler 1."));

        screen.Find("button[aria-label='Check out Toddler 1']").Click();
        screen.Find("button[aria-label='Release Toddler 1 to Ana Santos']").Click();

        screen.WaitForAssertion(() => Assert.Equal(
            "Not saved: Toddler 1 released to Ana Santos. Ana Santos may not pick up Toddler 1.",
            screen.Find("[data-testid=entry-refused] span").TextContent));
        Assert.Equal("1", screen.FindAll("[data-testid=room-count]")[0].TextContent);
        Assert.StartsWith("Here since", screen.FindAll("[data-testid=child-status]")[0].TextContent);
    }

    /// <summary>The children named may leave as their parents allowed (Alberta plan, task 18).</summary>
    private void Allow(params (int Toddler, MayLeave Permission)[] permissions) => store.Day = store.Day with
    {
        Children = [.. Toddlers.Select((c, i) => c with { Leaving = [.. permissions.Where(p => p.Toddler == i + 1).Select(p => p.Permission)] })],
    };

    private static readonly MayLeave ForSchool = new(LeavingFor.School, new(8, 20), "Walks with Grace to the school next door", "Ana Santos, on the enrolment form");

    [Fact]
    public void AChildWhoGoesToSchool_LeavesWithNobodyFromThePickupList_AndCanComeBack()
    {
        Allow((1, ForSchool));
        var screen = Render<RoomScreen>();
        screen.Find("button[aria-label='Check in Toddler 1']").Click();
        screen.Find("button[aria-label='Check out Toddler 1']").Click();

        var offered = screen.Find("[data-testid=may-leave]");
        Assert.Equal("Leaves for school at about 8:20 AM", offered.QuerySelector("[data-testid=may-leave-text]")!.TextContent);
        Assert.Equal("Walks with Grace to the school next door", offered.QuerySelector("[data-testid=may-leave-how]")!.TextContent);
        Assert.Contains("Allowed by Ana Santos, on the enrolment form", offered.TextContent);
        // The pickup list is there too, for the days somebody comes for the child.
        Assert.Equal(3, screen.FindAll("[data-testid=pickup-person]").Count);

        // Tapped twice, it is one entry.
        var left = screen.Find("button[aria-label='Toddler 1 left for school']");
        Assert.False(left.HasAttribute("disabled"));
        left.Click();
        screen.WaitForAssertion(() => Assert.Equal("Toddler 1 left for school.", screen.Find("[data-testid=room-message]").TextContent));
        Assert.Empty(screen.FindAll("[data-testid=check-out]"));
        Assert.Equal("Left for school at 10:00 AM", screen.FindAll("[data-testid=child-status]")[0].TextContent);
        var entry = Assert.Single(store.Saved, e => e.Kind == AttendanceKind.ChildCheckedOut);
        Assert.Equal((Toddlers[0].Id, (Guid?)null, LeavingFor.School), (entry.ChildId!.Value, entry.PickedUpBy, entry.LeftFor));

        // After school.
        time.Advance(TimeSpan.FromHours(5));
        screen.Find("button[aria-label='Check in Toddler 1']").Click();
        screen.WaitForAssertion(() => Assert.Equal("Here since 3:00 PM", screen.FindAll("[data-testid=child-status]")[0].TextContent));
    }

    [Fact]
    public void AChildWhoMayLeaveOnTheirOwn_WaitsForTheTime_WhichComesWhileThePanelIsOpen()
    {
        // It is 10:00. Nobody is on Toddler 2's pickup list, so the panel says that too, without telling staff to keep them.
        Allow((2, new(LeavingFor.Home, new(10, 1), null, "Rosa Lind, by email")));
        var screen = Render<RoomScreen>();
        screen.Find("button[aria-label='Check in Toddler 2']").Click();
        screen.Find("button[aria-label='Check out Toddler 2']").Click();

        Assert.Equal("May leave on their own from 10:01 AM", screen.Find("[data-testid=may-leave-text]").TextContent);
        Assert.Equal(
            "No one is on Toddler 2's pickup list, so don't give Toddler 2 to anyone until a director or a guardian confirms who may.",
            Squash(screen.Find("[data-testid=no-pickup]").TextContent, keepSpaces: true));
        Assert.True(screen.Find("button[aria-label='Toddler 2 left on their own']").HasAttribute("disabled"));

        time.Advance(TimeSpan.FromMinutes(1));
        time.Tick();
        screen.WaitForAssertion(() => Assert.False(screen.Find("button[aria-label='Toddler 2 left on their own']").HasAttribute("disabled")));
        screen.Find("button[aria-label='Toddler 2 left on their own']").Click();
        screen.WaitForAssertion(() => Assert.Equal("Toddler 2 left on their own.", screen.Find("[data-testid=room-message]").TextContent));
        Assert.Equal("Left on their own at 10:01 AM", screen.FindAll("[data-testid=child-status]")[1].TextContent);
        Assert.Equal(LeavingFor.Home, Assert.Single(store.Saved, e => e.Kind == AttendanceKind.ChildCheckedOut).LeftFor);
    }

    [Fact]
    public void TheChildrenWhoGoToSchool_LeaveTogether_AndOneWithoutPermissionStays()
    {
        Allow((1, ForSchool), (2, ForSchool), (3, ForSchool), (5, new(LeavingFor.Home, new(9, 0), null, "Rosa Lind")));
        var screen = Render<RoomScreen>();
        foreach (var i in new[] { 1, 2, 4, 5 })
        {
            screen.Find($"button[aria-label='Check in Toddler {i}']").Click();
        }
        foreach (var i in new[] { 1, 2, 3, 4, 5 })
        {
            screen.Find($"input[aria-label='Select Toddler {i}']").Change(true);
        }

        screen.Find("[data-testid=selected-left-for-school]").Click();
        screen.Find("[data-testid=selected-left-for-school]").Click();

        screen.WaitForAssertion(() => Assert.Equal([Toddlers[0].Id, Toddlers[1].Id], store.Saved.Where(e => e.LeftFor == LeavingFor.School).Select(e => e.ChildId!.Value)));
        Assert.Equal(
            "Left for school: 2 children. 1 child was not checked in. Still checked in, because no parent allowed it: Toddler 4, Toddler 5.",
            screen.Find("[data-testid=room-message]").TextContent);
        Assert.Equal(
            ["Left for school at 10:00 AM", "Left for school at 10:00 AM", "Not here yet", "Here since 10:00 AM", "Here since 10:00 AM"],
            screen.FindAll("[data-testid=child-status]").Take(5).Select(s => s.TextContent));
    }

    [Fact]
    public void AChildAParentCheckedInAtTheDoor_SaysSo_AndStaffCheckThemOutAsAlways()
    {
        // Gaps in the plan, task 3. It is 10:00.
        AttendanceRecord Of(int toddler, AttendanceKind kind, int minutesAgo, string? parent) => new(
            Guid.NewGuid(), kind, time.GetUtcNow().AddMinutes(-minutesAgo), time.GetUtcNow().AddMinutes(-minutesAgo), Toddlers[toddler - 1].Id,
            RoomId: kind == AttendanceKind.ChildCheckedIn ? BusyBees.Id : null, ByParent: parent);
        store.AtTheDoor.AddRange(
        [
            Of(1, AttendanceKind.ChildCheckedIn, 60, "Ana Santos"), Of(2, AttendanceKind.ChildCheckedIn, 50, null),
            Of(3, AttendanceKind.ChildCheckedIn, 45, "Rosa Lind"), Of(3, AttendanceKind.ChildCheckedOut, 5, "Rosa Lind"),
        ]);
        var screen = Render<RoomScreen>();
        Assert.Equal(
            ["Here since 9:00 AM, checked in by Ana Santos", "Here since 9:10 AM", "Gone home at 9:55 AM, checked out by Rosa Lind", "Not here yet"],
            Enumerable.Range(1, 4).Select(i => StatusOf(screen, i)));

        screen.Find("button[aria-label='Check out Toddler 1']").Click();
        Assert.Equal(3, screen.FindAll("[data-testid=pickup-person]").Count);
    }

    // Gaps in the plan, task 2: what families said about today, and finding out about a child nobody told about.

    /// <summary>It is 10:00: each toddler's usual visits today, as the test says (none given: not known), and what was said.</summary>
    private void Expect(IReadOnlyDictionary<int, DayVisit[]> usual, params AttendanceNoticeRecord[] said)
    {
        store.Now = time.GetUtcNow;
        store.Day = store.Day with { Children = [.. Toddlers.Select((c, i) => c with { Usual = usual.GetValueOrDefault(i + 1) })], Notices = said };
    }

    private static readonly DayVisit[] FromHalfPastEight = [new(new(8, 30), new(17, 0))];

    private static AttendanceNoticeRecord SaidOf(int toddler, AttendanceNoticeKind kind) => new(Guid.NewGuid(), Toddlers[toddler - 1].Id, kind, new(2026, 12, 4), new(2026, 12, 4))
    {
        ToldBy = "Ana Santos", Heard = HeardBy.FamilyPage, RecordedAtUtc = new(2026, 12, 4, 12, 5, 0, TimeSpan.Zero), RecordedBy = "Ana Santos",
    };

    private static string[] LinesOf(IRenderedComponent<RoomScreen> screen, int toddler) =>
        [.. screen.FindAll("[data-testid=child-row]")[toddler - 1].QuerySelectorAll("[data-testid=child-expected], [data-testid=child-notice]").Select(l => Squash(l.TextContent, keepSpaces: true))];

    private static string StatusOf(IRenderedComponent<RoomScreen> screen, int toddler) => screen.FindAll("[data-testid=child-status]")[toddler - 1].TextContent;

    [Fact]
    public void WhatAFamilySaid_ShowsUnderTheChild_AndOnlyAChildNobodyToldAboutIsAskedAfter()
    {
        Expect(
            new Dictionary<int, DayVisit[]> { [1] = FromHalfPastEight, [2] = FromHalfPastEight, [3] = FromHalfPastEight, [4] = [new(new(9, 45), new(17, 0))], [5] = [] },
            SaidOf(2, AttendanceNoticeKind.Away) with { LastDay = new(2026, 12, 7), Reason = AwayReason.Sick, Note = "Fever since last night" },
            SaidOf(3, AttendanceNoticeKind.Late) with { At = new(11, 0) },
            SaidOf(6, AttendanceNoticeKind.Pickup) with { Person = new("Bob Reyes", "Uncle", "416-555-0142"), At = new(15, 0) });
        var screen = Render<RoomScreen>();

        Assert.Equal(["Not here yet", "Away today", "Not here yet", "Not here yet", "Not here yet", "Not here yet", "Not here yet"], Enumerable.Range(1, 7).Select(i => StatusOf(screen, i)));
        Assert.Equal(["No word yet: usually comes at 8:30 AM"], LinesOf(screen, 1));
        Assert.Equal(["Away until December 7. Sick. Fever since last night. Ana Santos on their page, 7:05 AM"], LinesOf(screen, 2));
        Assert.Equal(["Coming at about 11:00 AM. Ana Santos on their page, 7:05 AM"], LinesOf(screen, 3));
        Assert.Equal(["Usually comes at 9:45 AM"], LinesOf(screen, 4));
        Assert.Equal(["Doesn't usually come today"], LinesOf(screen, 5));
        Assert.Equal(["Bob Reyes (Uncle) picks up today, at about 3:00 PM. 416-555-0142. Ana Santos on their page, 7:05 AM"], LinesOf(screen, 6));
        Assert.Empty(LinesOf(screen, 7));

        // Nothing to find out about the one who is away, nor the one who doesn't come today. The first stands out.
        Assert.Equal(new[] { 1, 3, 4, 6, 7 }.Select(i => $"Find out about Toddler {i}"), screen.FindAll("[data-testid=follow-up-button]").Select(b => b.GetAttribute("aria-label")));
        Assert.Contains("ask", screen.FindAll("[data-testid=follow-up-button]")[0].ClassList);
        Assert.Single(screen.FindAll(".expected.ask"));

        // Half an hour after the fourth usually comes, with nobody touching the screen.
        time.Advance(TimeSpan.FromMinutes(5));
        time.Advance(TimeSpan.FromMinutes(10));
        time.Tick();
        screen.WaitForAssertion(() => Assert.Equal(["No word yet: usually comes at 9:45 AM"], LinesOf(screen, 4)));

        // Once she is here, what was said about her arrival is over.
        screen.Find("button[aria-label='Check in Toddler 3']").Click();
        screen.WaitForAssertion(() => Assert.Empty(LinesOf(screen, 3)));
        Assert.Equal("Here since 10:15 AM", StatusOf(screen, 3));
    }

    [Fact]
    public void StaffFindOut_ThatAChildIsAway_AndWriteDownWhoSaidSo()
    {
        Expect(new Dictionary<int, DayVisit[]> { [1] = FromHalfPastEight });
        var screen = Render<RoomScreen>();
        screen.Find("button[aria-label='Find out about Toddler 1']").Click();

        // Who to call: never the parent who may not pick him up.
        Assert.Equal(
            ["Ana Santos Mother 416-555-0101", "Ben Okafor Neighbour No phone number on file"],
            screen.FindAll("[data-testid=follow-up-person]").Select(p => Squash(p.TextContent, keepSpaces: true)));
        Assert.True(Button(screen, "Save").HasAttribute("disabled"));
        Assert.Equal(["Not coming today", "Coming later", "Nobody answered"], screen.FindAll(".choice").Select(c => c.TextContent.Trim()));

        screen.FindAll(".choice input")[0].Change("on");
        Button(screen, "Save").Click();
        Assert.Equal("Choose why the child is away.", screen.Find("[data-testid=follow-up-problem]").TextContent);
        screen.Find("select[id$=reason]").Change("Sick");
        Button(screen, "Save").Click();
        Assert.Equal("Enter who in the family said so.", screen.Find("[data-testid=follow-up-problem]").TextContent);
        screen.Find("select[id$=who]").Change("-");
        screen.Find("input[id$=other]").Change(" Rosa Lind ");
        screen.Find("input[id$=until]").Change("2026-12-07");
        screen.Find("input[id$=note]").Change("Stomach bug");
        Assert.Empty(store.SavedNotices);

        // The connection drops: what was typed stays, and the second try stores it once.
        store.NextNotice = _ => throw new HttpRequestException("No route");
        Button(screen, "Save").Click();
        screen.WaitForAssertion(() => Assert.StartsWith("This wasn't saved: no connection to the server.", screen.Find("[data-testid=follow-up-problem]").TextContent));
        store.NextNotice = null;
        Button(screen, "Save").Click();

        screen.WaitForAssertion(() => Assert.Equal("Saved for Toddler 1: Away until December 7.", screen.Find("[data-testid=room-message]").TextContent));
        var saved = Assert.Single(store.SavedNotices);
        Assert.Equal(
            new AttendanceNoticeRecord(
                saved.Id, Toddlers[0].Id, AttendanceNoticeKind.Away, new(2026, 12, 4), new(2026, 12, 7), null, AwayReason.Sick, null, "Stomach bug", "Rosa Lind", HeardBy.Phone),
            saved);
        Assert.Empty(screen.FindAll("[data-testid=follow-up]"));
        screen.WaitForAssertion(() => Assert.Equal("Away today", StatusOf(screen, 1)));
        Assert.Equal(["Away until December 7. Sick. Stomach bug. Rosa Lind by phone, 10:00 AM, written down by Grace Mensah"], LinesOf(screen, 1));
        Assert.Empty(screen.FindAll("button[aria-label='Find out about Toddler 1']"));
    }

    [Fact]
    public void ACallNobodyAnswered_IsWrittenDown_AndTheScreenAsksAgainHalfAnHourLater()
    {
        Expect(new Dictionary<int, DayVisit[]> { [1] = FromHalfPastEight });
        var screen = Render<RoomScreen>();
        screen.Find("button[aria-label='Find out about Toddler 1']").Click();
        screen.FindAll(".choice input")[2].Change("on");
        Assert.Equal("10:00", screen.Find("input[id$=time]").GetAttribute("value"));
        screen.Find("input[id$=time]").Change("10:05");
        Button(screen, "Save").Click();
        Assert.Equal("That time is later than now.", screen.Find("[data-testid=follow-up-problem]").TextContent);
        screen.Find("input[id$=time]").Change("09:58");
        Button(screen, "Save").Click();

        screen.WaitForAssertion(() => Assert.Equal(["Usually comes at 8:30 AM", "Nobody answered at 9:58 AM. Written down by Grace Mensah, 10:00 AM"], LinesOf(screen, 1)));
        Assert.Empty(screen.FindAll(".expected.ask"));
        Assert.Single(screen.FindAll("button[aria-label='Find out about Toddler 1']"));

        time.Advance(TimeSpan.FromMinutes(28));
        time.Tick();
        screen.WaitForAssertion(() => Assert.Equal("No word yet: usually comes at 8:30 AM", LinesOf(screen, 1)[0]));

        // The server knows better: the child is here on another tablet.
        screen.Find("button[aria-label='Find out about Toddler 1']").Click();
        screen.FindAll(".choice input")[1].Change("on");
        screen.Find("input[id$=time]").Change("11:30");
        screen.Find("select[id$=who]").Change("Ana Santos");
        store.NextNotice = _ => Task.FromResult(ClassroomSaveResult.Refuse("Toddler is at the centre now."));
        Button(screen, "Save").Click();
        screen.WaitForAssertion(() => Assert.Equal("This wasn't saved: Toddler is at the centre now.", screen.Find("[data-testid=follow-up-problem]").TextContent));
        Assert.Single(store.SavedNotices);
    }

    [Fact]
    public void AChildStillHere_AfterTheTimeTheyGoHome_IsAskedAfterToo()
    {
        Expect(new Dictionary<int, DayVisit[]> { [1] = [new(new(8, 0), new(9, 45))] });
        var screen = Render<RoomScreen>();
        screen.Find("button[aria-label='Check in Toddler 1']").Click();
        screen.WaitForAssertion(() => Assert.StartsWith("Here since", StatusOf(screen, 1)));
        Assert.Empty(LinesOf(screen, 1));
        Assert.Empty(screen.FindAll("button[aria-label='Find out about Toddler 1']"));

        time.Advance(TimeSpan.FromMinutes(15));
        time.Tick();
        screen.WaitForAssertion(() => Assert.Equal(["Still here: usually picked up by 9:45 AM"], LinesOf(screen, 1)));
        screen.Find("button[aria-label='Find out about Toddler 1']").Click();
        Assert.Equal("Nobody has come for Toddler 1 yet", screen.Find("[data-testid=follow-up] h4").TextContent);
        Assert.Equal(["Someone is on their way", "Nobody answered"], screen.FindAll(".choice").Select(c => c.TextContent.Trim()));
        screen.FindAll(".choice input")[0].Change("on");
        screen.Find("input[id$=time]").Change("10:40");
        screen.Find("select[id$=who]").Change("Ana Santos");
        Button(screen, "Save").Click();

        screen.WaitForAssertion(() => Assert.Equal(["Picked up today at about 10:40 AM. Ana Santos by phone, 10:15 AM, written down by Grace Mensah"], LinesOf(screen, 1)));
        Assert.Empty(screen.FindAll("button[aria-label='Find out about Toddler 1']"));
        time.Advance(TimeSpan.FromMinutes(55));
        time.Tick();
        screen.WaitForAssertion(() => Assert.Equal("Still here: should have been picked up at about 10:40 AM", LinesOf(screen, 1)[0]));
    }

    [Fact]
    public void SomeoneAParentNamedForToday_IsFirstOnTheList_AndTheReleaseCarriesTheParentsWord()
    {
        var word = SaidOf(1, AttendanceNoticeKind.Pickup) with { Person = new("Bob Reyes", "Uncle", "416-555-0142") };
        Expect(new Dictionary<int, DayVisit[]>(), word);
        store.Day = store.Day with
        {
            Children = [Toddlers[0] with { Pickup = NamedPickups.With(Toddlers[0].PickupList, store.Day.NoticesOf(Toddlers[0].Id)) }, .. Toddlers.Skip(1)],
        };
        var screen = Render<RoomScreen>();
        screen.Find("button[aria-label='Check in Toddler 1']").Click();
        screen.Find("button[aria-label='Check out Toddler 1']").Click();

        Assert.Equal(["Bob Reyes", "Ana Santos", "Ben Okafor", "Daniel Santos"], screen.FindAll("[data-testid=pickup-name]").Select(n => n.TextContent));
        Assert.Equal("May pick up today only, as Ana Santos said", screen.FindAll("[data-testid=pickup-status]")[0].TextContent);
        Assert.Equal("Check their photo ID", Assert.Single(screen.FindAll("[data-testid=pickup-check-id]")).TextContent);
        screen.Find("button[aria-label='Release Toddler 1 to Bob Reyes']").Click();

        screen.WaitForAssertion(() => Assert.Equal("Toddler 1 released to Bob Reyes.", screen.Find("[data-testid=room-message]").TextContent));
        Assert.Equal(word.Id, Assert.Single(store.Saved, e => e.Kind == AttendanceKind.ChildCheckedOut).PickedUpBy);
        // Gone home, there is nothing more to say about who picks her up.
        Assert.Empty(LinesOf(screen, 1));
    }

    [Fact]
    public void ThePickupListOfADay_LeavesOutWhoMayNever_AndShowsEveryoneOnce()
    {
        PickupPerson[] list = [Ana, Ben, Daniel with { Phone = "416-555-0199" }];
        IReadOnlyList<PickupPerson> With(string name, string? phone = null) =>
            NamedPickups.With(list, DayNotices.On([SaidOf(1, AttendanceNoticeKind.Pickup) with { Person = new(name, "Friend", phone) }], new(2026, 12, 4)));

        Assert.Same(list, NamedPickups.With(list, DayNotices.None));
        Assert.Equal(["Bob Reyes", "Ana Santos", "Ben Okafor", "Daniel Santos"], With("Bob Reyes").Select(p => p.Name));
        // The father, by his name or his phone number.
        Assert.Same(list, With("daniel santos"));
        Assert.Same(list, With("Dan S.", "(416) 555-0199"));
        // The mother is on the list anyway; the neighbour isn't, so today he shows as named.
        Assert.Same(list, With("Ana Santos"));
        Assert.Equal([("Ben Okafor", PickupStatus.MayPickUp), ("Ana Santos", PickupStatus.MayPickUp), ("Daniel Santos", PickupStatus.MayNotPickUp)], With("Ben Okafor").Select(p => (p.Name, p.Status)));
    }

    [Fact]
    public void ARoomWithNobodyWhoGoesToSchool_IsNotAskedAboutIt()
    {
        var screen = Render<RoomScreen>();
        Assert.Empty(screen.FindAll("[data-testid=selected-left-for-school]"));
        screen.Find("button[aria-label='Check in Toddler 1']").Click();
        screen.Find("button[aria-label='Check out Toddler 1']").Click();
        Assert.Empty(screen.FindAll("[data-testid=may-leave]"));
    }

    [Fact]
    public void AChildWithNobodyOnThePickupList_CantBeReleasedFromTheTablet()
    {
        var screen = Render<RoomScreen>();
        screen.Find("button[aria-label='Check in Toddler 2']").Click();
        screen.Find("button[aria-label='Check out Toddler 2']").Click();

        Assert.Equal(
            "No one is on Toddler 2's pickup list. Don't release Toddler 2 until a director or a guardian confirms who may.",
            Squash(screen.Find("[data-testid=no-pickup]").TextContent, keepSpaces: true));
        Assert.Empty(screen.FindAll("button[aria-label^='Release']"));
        Button(screen, "Cancel").Click();
        Assert.Empty(screen.FindAll("[data-testid=check-out]"));
    }

    [Fact]
    public void TheScreen_LoadsTheDayAgainEveryTenMinutes_SoPhotoLinksStayFresh()
    {
        var screen = Render<RoomScreen>();
        store.SavedElsewhere.Add(new ClassroomEntry(Guid.NewGuid(), AttendanceKind.ChildCheckedIn, time.GetUtcNow(), ChildId: Toddlers[3].Id, RoomId: BusyBees.Id));

        time.Advance(TimeSpan.FromMinutes(9));
        time.Tick();
        Assert.Equal("0", screen.FindAll("[data-testid=room-count]")[0].TextContent);

        time.Advance(RoomScreen.ReloadEvery - TimeSpan.FromMinutes(9));
        time.Tick();
        screen.WaitForAssertion(() => Assert.Equal("1", screen.FindAll("[data-testid=room-count]")[0].TextContent));
    }

    [Fact]
    public void WhenTheClockGoesBack_TheScreenLoadsTheDayAgain()
    {
        // The demo clock moved back to 7:15 (Milestone 1.2, task 8): the day and the ratio windows
        // must follow at the next tick, not ten minutes of the new time later.
        var screen = Render<RoomScreen>();
        store.SavedElsewhere.Add(new ClassroomEntry(Guid.NewGuid(), AttendanceKind.ChildCheckedIn, time.GetUtcNow(), ChildId: Toddlers[3].Id, RoomId: BusyBees.Id));

        time.Advance(TimeSpan.FromHours(-3));
        time.Tick();

        screen.WaitForAssertion(() => Assert.Equal("1", screen.FindAll("[data-testid=room-count]")[0].TextContent));
    }

    [Fact]
    public void ALockedTablet_GoesBackToTheLockScreen()
    {
        var screen = Render<RoomScreen>(p => p.Add(s => s.LockedUrl, "/tablet"));
        store.Next = _ => throw new ClassroomLockedException("Locked.");

        screen.Find("button[aria-label='Check in Toddler 1']").Click();

        var navigation = Services.GetRequiredService<NavigationManager>();
        screen.WaitForAssertion(() => Assert.EndsWith("/tablet", navigation.Uri));
    }

    [Fact]
    public void ALockedTablet_InTheApp_CallsBackWithWhy_InsteadOfLeavingThePage()
    {
        // Milestone 1.7, task 3: the app shows its own lock screen in place.
        var why = new List<string>();
        var screen = Render<RoomScreen>(p => p.Add(s => s.OnLocked, (string message) => why.Add(message)));
        var navigation = Services.GetRequiredService<NavigationManager>();
        var before = navigation.Uri;
        store.Next = _ => throw new ClassroomLockedException("Your session has ended. Unlock the tablet again.");

        screen.Find("button[aria-label='Check in Toddler 1']").Click();

        screen.WaitForAssertion(() => Assert.Equal(["Your session has ended. Unlock the tablet again."], why));
        Assert.Equal(before, navigation.Uri);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ATabletLockedWhileItsRoomWasLoadingOrSaving_HearsNothingMoreOfThatRoom(bool loading)
    {
        // Somebody unlocks the tablet and locks it again at once, or hands it to the parents with their
        // code on it. The room they left finds the tablet locked, which the app did itself.
        var answer = new TaskCompletionSource<ClassroomSaveResult>();
        var why = new List<string>();
        if (loading)
        {
            store.BeforeLoad = () => answer.Task;
        }
        store.Next = _ => answer.Task;
        var navigation = Services.GetRequiredService<NavigationManager>();
        var before = navigation.Uri;
        var inTheApp = Render<RoomScreen>(p => p.Add(s => s.OnLocked, (string message) => why.Add(message)));
        var onTheWeb = Render<RoomScreen>(p => p.Add(s => s.LockedUrl, "/tablet"));
        if (!loading)
        {
            inTheApp.Find("button[aria-label='Check in Toddler 1']").Click();
            onTheWeb.Find("button[aria-label='Check in Toddler 1']").Click();
        }

        await DisposeComponentsAsync();
        answer.SetException(new ClassroomLockedException("This tablet is locked."));
        await Renderer.Dispatcher.InvokeAsync(() => { });

        Assert.Empty(why);
        Assert.Equal(before, navigation.Uri);
    }

    [Fact]
    public void WhenTheDayCantLoad_TheScreenSaysSo_AndTriesAgain()
    {
        store.FailLoads = 1;
        var screen = Render<RoomScreen>();
        Assert.Equal(
            "Today's attendance couldn't be loaded. Check the connection, then try again.",
            screen.Find("[data-testid=room-load-error] p").TextContent);

        screen.Find("[data-testid=room-load-error] button").Click();
        screen.WaitForAssertion(() => Assert.Equal(2, screen.FindAll("[data-testid=room-tab]").Count));
    }

    [Fact]
    public void AChildsReport_OpensAtCheckIn_TakesAMeal_ThenAChange_ThenARemoval()
    {
        var screen = Render<RoomScreen>();
        Assert.Empty(screen.FindAll("button[aria-label='Report for Toddler 1']"));

        screen.Find("button[aria-label='Check in Toddler 1']").Click();
        screen.Find("button[aria-label='Report for Toddler 1']").Click();
        Assert.Equal("Nothing in today's report yet.", screen.Find("[data-testid=report-empty]").TextContent);

        Button(screen, "Add an entry").Click();
        Assert.Equal("Meal", screen.Find("[data-testid=report] [id$='-kind']").GetAttribute("value"));
        // At 10:00 with no menu, a meal starts as the morning snack.
        Assert.Equal("MorningSnack", screen.Find("[data-testid=report] [id$='-meal']").GetAttribute("value"));
        screen.Find("[data-testid=report] [id$='-meal']").Change("Lunch");
        screen.Find("[data-testid=report] [id$='-eaten']").Change("Most");
        screen.Find("[data-testid=report] [id$='-text']").Change("  Rice and beans ");
        Button(screen, "Save").Click();
        screen.WaitForAssertion(() => Assert.Equal("Lunch: Rice and beans. Ate most.", screen.Find("[data-testid=report-text]").TextContent));
        screen.WaitForAssertion(() => Assert.Single(store.SavedReports));
        var meal = store.SavedReports[0];
        Assert.Equal((Toddlers[0].Id, ReportEntryKind.Meal, MealKind.Lunch, AmountEaten.Most, "Rice and beans"), (meal.ChildId, meal.Kind, meal.Meal, meal.Eaten, meal.Text));
        Assert.Equal(time.GetUtcNow(), meal.OccurredAtUtc);
        // The check-in went first: the report opens with it.
        Assert.Single(store.Saved);

        screen.Find("button[aria-label='Change the meal at 10:00 AM']").Click();
        Assert.Equal("Most", screen.Find("[data-testid=report] [id$='-eaten']").GetAttribute("value"));
        screen.Find("[data-testid=report] [id$='-eaten']").Change("All");
        Button(screen, "Save the change").Click();
        screen.WaitForAssertion(() => Assert.Equal("Lunch: Rice and beans. Ate all.", screen.Find("[data-testid=report-text]").TextContent));
        screen.WaitForAssertion(() => Assert.Equal(2, store.SavedReports.Count));
        Assert.Equal(meal.Id, store.SavedReports[1].ReplacesEntryId);

        screen.Find("button[aria-label='Remove the meal at 10:00 AM']").Click();
        Button(screen, "Yes, remove").Click();
        screen.WaitForAssertion(() => Assert.Single(screen.FindAll("[data-testid=report-empty]")));
        screen.WaitForAssertion(() => Assert.Equal(3, store.SavedReports.Count));
        Assert.Equal((ReportEntryKind.Removed, store.SavedReports[1].Id), (store.SavedReports[2].Kind, store.SavedReports[2].ReplacesEntryId));

        // Loaded again from the store, the report is the same.
        store.Watchers.Single()().GetAwaiter().GetResult();
        screen.WaitForAssertion(() => Assert.Single(screen.FindAll("[data-testid=report-empty]")));
    }

    [Fact]
    public void ANapForFiveAtOnce_ThenOneChildsWakeTime()
    {
        // 1.3 checklist: "Log a nap for 5 children at once, then edit one child's wake time."
        var screen = Render<RoomScreen>();
        for (var i = 1; i <= 5; i++)
        {
            screen.Find($"button[aria-label='Check in Toddler {i}']").Click();
        }
        for (var i = 1; i <= 6; i++)
        {
            screen.Find($"input[aria-label='Select Toddler {i}']").Change(true);
        }
        Button(screen, "Add to the report of selected").Click();
        screen.Find("#bulk-kind").Change("Nap");
        screen.Find("#bulk-asleep").Change("09:30");
        Button(screen, "Save for 6 children").Click();
        screen.WaitForAssertion(() => Assert.Equal(
            "Added to the report (nap): 5 children. 1 child was not checked in today, so their report isn't open.",
            screen.Find("[data-testid=room-message]").TextContent.Trim()));
        screen.WaitForAssertion(() => Assert.Equal(5, store.SavedReports.Count));
        Assert.Equal(Toddlers.Take(5).Select(t => t.Id), store.SavedReports.Select(e => e.ChildId));
        Assert.Equal(5, store.SavedReports.Select(e => e.Id).Distinct().Count());
        Assert.All(store.SavedReports, e => Assert.Equal(new DateTimeOffset(2026, 12, 4, 14, 30, 0, TimeSpan.Zero), e.StartedAtUtc));
        Assert.All(store.SavedReports, e => Assert.Null(e.EndedAtUtc));
        Assert.Empty(screen.FindAll("[data-testid=report-form]"));

        // An hour later, Toddler 2 woke at 10:45.
        time.Advance(TimeSpan.FromHours(1));
        screen.Find("button[aria-label='Report for Toddler 2']").Click();
        Assert.Equal("Asleep since 9:30 AM.", screen.Find("[data-testid=report-text]").TextContent);
        screen.Find("button[aria-label='Change the nap at 9:30 AM']").Click();
        Assert.Equal("09:30", screen.Find("[data-testid=report] [id$='-asleep']").GetAttribute("value"));
        screen.Find("[data-testid=report] [id$='-woke']").Change("10:45");
        Button(screen, "Save the change").Click();
        screen.WaitForAssertion(() => Assert.Equal("Napped 9:30 AM to 10:45 AM (1 h 15 min).", screen.Find("[data-testid=report-text]").TextContent));
        screen.WaitForAssertion(() => Assert.Equal(6, store.SavedReports.Count));
        var change = store.SavedReports[5];
        Assert.Equal((Toddlers[1].Id, store.SavedReports[1].Id), (change.ChildId, change.ReplacesEntryId));
        Assert.Equal(new DateTimeOffset(2026, 12, 4, 15, 45, 0, TimeSpan.Zero), change.EndedAtUtc);

        // The others are still asleep.
        Button(screen, "Close the report").Click();
        screen.Find("button[aria-label='Report for Toddler 3']").Click();
        Assert.Equal("Asleep since 9:30 AM.", screen.Find("[data-testid=report-text]").TextContent);
    }

    [Fact]
    public void ASleepingChild_IsDueACheck_ThatStandsOutWhenLate_AndAnInfantsCheckAsksHowTheyLie()
    {
        // Milestone 1.6, task 3: Busy Bees checks every 15 minutes, Tiny Steps every 10.
        var baby = new ClassroomChild(Guid.NewGuid(), "Baby Reyes", TinySteps.Id, new DateOnly(2026, 3, 1), []);
        store.Day = store.Day with
        {
            Rooms = [BusyBees with { SleepCheckMinutes = 15 }, TinySteps with { SleepCheckMinutes = 10 }],
            Children = [.. Toddlers, baby],
        };
        var screen = Render<RoomScreen>();
        screen.Find("button[aria-label='Check in Toddler 1']").Click();
        // Awake: no check is due.
        Assert.Empty(screen.FindAll("[data-testid=sleep-check-due]"));

        // Asleep since 9:50: the first check is due at 10:05.
        screen.Find("input[aria-label='Select Toddler 1']").Change(true);
        Button(screen, "Add to the report of selected").Click();
        screen.Find("#bulk-kind").Change("Nap");
        screen.Find("#bulk-asleep").Change("09:50");
        Button(screen, "Save").Click();
        screen.WaitForAssertion(() => Assert.Equal("Sleep check due at 10:05 AM", screen.Find("[data-testid=sleep-check-due]").TextContent.Trim()));
        Assert.DoesNotContain("late", screen.Find("[data-testid=sleep-check-due]").ClassName);
        // The entry form doesn't offer a sleep check: it has its own button.
        Assert.DoesNotContain(screen.FindAll("#bulk-kind option"), o => o.TextContent == "Sleep check");

        // At 10:09, with nobody touching the screen, it shows as late.
        time.Advance(TimeSpan.FromMinutes(9));
        time.Tick();
        screen.WaitForAssertion(() => Assert.Equal("Sleep check late: was due at 10:05 AM", screen.Find("[data-testid=sleep-check-due]").TextContent.Trim()));
        Assert.Contains("late", screen.Find("[data-testid=sleep-check-due]").ClassName);
        Assert.Equal("alert", screen.Find("[data-testid=sleep-check-due]").GetAttribute("role"));

        screen.Find("button[aria-label='Sleep check for Toddler 1']").Click();
        screen.WaitForAssertion(() => Assert.Equal("Sleep check saved for Toddler 1.", screen.Find("[data-testid=room-message]").TextContent.Trim()));
        screen.WaitForAssertion(() => Assert.Equal(2, store.SavedReports.Count));
        var check = store.SavedReports[1];
        Assert.Equal((ReportEntryKind.SleepCheck, Toddlers[0].Id, (SleepPosition?)null, time.GetUtcNow()), (check.Kind, check.ChildId, check.Position, check.OccurredAtUtc));
        Assert.Equal("Sleep check due at 10:24 AM", screen.Find("[data-testid=sleep-check-due]").TextContent.Trim());

        // The report shows the check, marked late. QA BUG-008: it can't be changed or removed, only
        // corrected with a reason; in a toddler room, which records no position, only as logged by mistake.
        screen.Find("button[aria-label='Report for Toddler 1']").Click();
        var entry = screen.FindAll("[data-testid=report-entry]").Single(e => e.TextContent.Contains("Sleep check.", StringComparison.Ordinal));
        Assert.Equal("Late: more than 15 minutes after the one before", entry.QuerySelector("[data-testid=sleep-check-late]")!.TextContent);
        Assert.Empty(screen.FindAll("button[aria-label='Change the sleep check at 10:09 AM']"));
        Assert.Empty(screen.FindAll("button[aria-label='Remove the sleep check at 10:09 AM']"));
        screen.Find("button[aria-label='Correct the sleep check at 10:09 AM']").Click();
        var correction = screen.Find("[data-testid=sleep-check-correction]");
        Assert.Equal(
            ["No check was made: logged by mistake", "Cancel"],
            correction.QuerySelectorAll("button").Select(b => b.TextContent.Trim()));
        Button(screen, "No check was made: logged by mistake").Click();
        Assert.Equal("Say why the sleep check is corrected.", screen.Find("[data-testid=sleep-check-correction] [role=alert]").TextContent);
        Assert.Equal(2, store.SavedReports.Count);
        screen.FindAll("[data-testid=sleep-check-correction] button").Single(b => b.TextContent.Trim() == "Cancel").Click();
        Assert.Empty(screen.FindAll("[data-testid=sleep-check-correction]"));
        Button(screen, "Close the report").Click();

        // An infant in Tiny Steps: the check asks how the baby is lying.
        screen.FindAll("[data-testid=room-tab]").Single(t => t.TextContent.Contains("Tiny Steps", StringComparison.Ordinal)).Click();
        screen.Find("button[aria-label='Check in Baby Reyes']").Click();
        screen.Find("input[aria-label='Select Baby Reyes']").Change(true);
        Button(screen, "Add to the report of selected").Click();
        screen.Find("#bulk-kind").Change("Nap");
        screen.Find("#bulk-asleep").Change("10:05");
        Button(screen, "Save").Click();
        screen.WaitForAssertion(() => Assert.Equal("Sleep check due at 10:15 AM", screen.Find("[data-testid=sleep-check-due]").TextContent.Trim()));
        screen.Find("button[aria-label='Sleep check for Baby Reyes']").Click();
        // Nothing is sent until the position is chosen.
        Assert.Equal(3, store.SavedReports.Count);
        Assert.Equal(
            ["Baby Reyes is on their back", "Baby Reyes is on their side", "Baby Reyes is on their front"],
            screen.FindAll("[role=group] button[aria-label^='Baby Reyes is']").Select(b => b.GetAttribute("aria-label")));
        // Until the store confirms it, the row says the check is saving.
        var answer = new TaskCompletionSource<ClassroomSaveResult>();
        store.NextReport = _ => answer.Task;
        screen.Find("button[aria-label='Baby Reyes is on their back']").Click();
        screen.WaitForAssertion(() => Assert.Equal(
            "Baby Reyes: Sleep check: on their back",
            screen.Find("[data-testid=child-row] [data-testid=saving]").GetAttribute("data-waiting")));
        answer.SetResult(ClassroomSaveResult.Ok);
        screen.WaitForAssertion(() => Assert.Equal(4, store.SavedReports.Count));
        screen.WaitForAssertion(() => Assert.Empty(screen.FindAll("[data-testid=saving]")));
        Assert.Equal((ReportEntryKind.SleepCheck, baby.Id, (SleepPosition?)SleepPosition.Back),
            (store.SavedReports[3].Kind, store.SavedReports[3].ChildId, store.SavedReports[3].Position));
        Assert.Equal("Sleep check saved for Baby Reyes: on their back.", screen.Find("[data-testid=room-message]").TextContent.Trim());

        // QA BUG-008: the infant's check is corrected with a reason, to how she lay.
        screen.Find("button[aria-label='Report for Baby Reyes']").Click();
        screen.FindAll("button").Single(b => (b.GetAttribute("aria-label") ?? "").StartsWith("Correct the sleep check at", StringComparison.Ordinal)).Click();
        Assert.Equal(
            ["Lying on their back", "Lying on their side", "Lying on their front", "No check was made: logged by mistake", "Cancel"],
            screen.FindAll("[data-testid=sleep-check-correction] button").Select(b => b.TextContent.Trim()));
        screen.Find("[data-testid=sleep-check-correction] input").Input("Pressed back by mistake");
        Button(screen, "Lying on their side").Click();
        screen.WaitForAssertion(() => Assert.Equal(5, store.SavedReports.Count));
        var corrected = store.SavedReports[4];
        Assert.Equal((ReportEntryKind.SleepCheck, (Guid?)store.SavedReports[3].Id, (SleepPosition?)SleepPosition.Side, "Pressed back by mistake"),
            (corrected.Kind, corrected.ReplacesEntryId, corrected.Position, corrected.Text));
        screen.WaitForAssertion(() => Assert.Equal("Corrected: Pressed back by mistake", screen.Find("[data-testid=sleep-check-corrected]").TextContent));
    }

    [Fact]
    public void AnEntryTheRulesRefuse_StaysOnTheForm_WithTheReason()
    {
        var screen = Render<RoomScreen>();
        screen.Find("button[aria-label='Check in Toddler 1']").Click();
        screen.Find("button[aria-label='Report for Toddler 1']").Click();
        Button(screen, "Add an entry").Click();
        screen.Find("[data-testid=report] [id$='-kind']").Change("Nap");
        screen.Find("[data-testid=report] [id$='-asleep']").Change("09:30");
        screen.Find("[data-testid=report] [id$='-woke']").Change("09:00");
        Button(screen, "Save").Click();
        Assert.Equal("The child woke before they fell asleep. Check the times.", screen.Find("[data-testid=report-form-error]").TextContent);

        screen.Find("[data-testid=report] [id$='-woke']").Change("10:30");
        Button(screen, "Save").Click();
        Assert.Equal("A nap can't end later than now.", screen.Find("[data-testid=report-form-error]").TextContent);
        Assert.Empty(store.SavedReports);
    }

    [Fact]
    public void AReportEntryTheServerRefuses_SaysWhy_AndLeavesTheReport()
    {
        store.NextReport = _ => Task.FromResult(ClassroomSaveResult.Refuse("Toddler isn't checked in today, so their report isn't open yet."));
        var screen = Render<RoomScreen>();
        screen.Find("button[aria-label='Check in Toddler 1']").Click();
        screen.Find("button[aria-label='Report for Toddler 1']").Click();
        Button(screen, "Add an entry").Click();
        screen.Find("[data-testid=report] [id$='-kind']").Change("Mood");
        screen.Find("[data-testid=report] [id$='-mood']").Change("Happy");
        Button(screen, "Save").Click();

        screen.WaitForAssertion(() => Assert.Equal(
            "Not saved: Toddler 1: Mood: happy. Toddler isn't checked in today, so their report isn't open yet.",
            Squash(screen.Find("[data-testid=entry-refused] span").TextContent, keepSpaces: true)));
        Assert.Single(screen.FindAll("[data-testid=report-empty]"));
    }

    [Fact]
    public void ReportEntriesWaitInLine_BehindTheCheckIn_WhenOffline()
    {
        var sent = new List<string>();
        store.Next = _ => throw new HttpRequestException("No connection");
        var screen = Render<RoomScreen>();
        screen.Find("button[aria-label='Check in Toddler 1']").Click();
        screen.Find("button[aria-label='Report for Toddler 1']").Click();
        Button(screen, "Add an entry").Click();
        screen.Find("[data-testid=report] [id$='-kind']").Change("Drink");
        screen.Find("[data-testid=report] [id$='-ml']").Change("120");
        Button(screen, "Save").Click();
        // It shows in the report at once, waiting to be sent.
        Assert.Equal("Drank 120 ml.", screen.Find("[data-testid=report-text]").TextContent);
        Assert.Empty(store.SavedReports);

        store.Next = e => { sent.Add("check-in"); return Task.FromResult(ClassroomSaveResult.Ok); };
        store.NextReport = e => { sent.Add("drink"); return Task.FromResult(ClassroomSaveResult.Ok); };
        time.Advance(RoomScreen.RetryAfter);
        time.Tick();
        screen.WaitForAssertion(() => Assert.Equal(["check-in", "drink"], sent));
        screen.WaitForAssertion(() => Assert.Empty(screen.FindAll("[data-testid=not-saved], [data-testid=saving]")));
    }

    [Fact]
    public void TodaysMenu_PreFillsLunch_SoTheEducatorPicksOnlyHowMuchWasEaten()
    {
        // 1.3 checklist: "Upload this week's menu; lunch pre-fills and the educator only picks how much was eaten."
        store.Day = store.Day with { Menu = [new MenuMeal(MealKind.Lunch, "Chicken, rice and peas"), new MenuMeal(MealKind.AfternoonSnack, "Apple slices")] };
        time.Advance(TimeSpan.FromHours(2)); // 12:00 in Toronto
        var screen = Render<RoomScreen>();
        screen.Find("button[aria-label='Check in Toddler 1']").Click();
        screen.Find("button[aria-label='Report for Toddler 1']").Click();
        Button(screen, "Add an entry").Click();

        Assert.Equal("Lunch", screen.Find("[data-testid=report] [id$='-meal']").GetAttribute("value"));
        Assert.Equal("Chicken, rice and peas", screen.Find("[data-testid=report] [id$='-text']").GetAttribute("value"));
        Assert.Equal("From today's menu.", screen.Find("[data-testid=menu-prefilled]").TextContent);
        screen.Find("[data-testid=report] [id$='-eaten']").Change("Most");
        Button(screen, "Save").Click();
        screen.WaitForAssertion(() => Assert.Equal("Lunch: Chicken, rice and peas. Ate most.", screen.Find("[data-testid=report-text]").TextContent));
        var lunch = Assert.Single(store.SavedReports);
        Assert.Equal((MealKind.Lunch, "Chicken, rice and peas", AmountEaten.Most), (lunch.Meal, lunch.Text, lunch.Eaten));

        // Another meal brings its own food; a meal with nothing on the menu leaves the food empty.
        Button(screen, "Add an entry").Click();
        screen.Find("[data-testid=report] [id$='-meal']").Change("AfternoonSnack");
        Assert.Equal("Apple slices", screen.Find("[data-testid=report] [id$='-text']").GetAttribute("value"));
        screen.Find("[data-testid=report] [id$='-meal']").Change("Dinner");
        Assert.Null(screen.Find("[data-testid=report] [id$='-text']").GetAttribute("value"));
        Assert.Empty(screen.FindAll("[data-testid=menu-prefilled]"));

        // What the educator types stays; and the menu's food doesn't follow into a note.
        screen.Find("[data-testid=report] [id$='-text']").Change("Leftover pasta");
        screen.Find("[data-testid=report] [id$='-meal']").Change("Lunch");
        Assert.Equal("Leftover pasta", screen.Find("[data-testid=report] [id$='-text']").GetAttribute("value"));
        Button(screen, "Cancel").Click();
        Button(screen, "Add an entry").Click();
        screen.Find("[data-testid=report] [id$='-kind']").Change("Note");
        Assert.Null(screen.Find("[data-testid=report] [id$='-text']").GetAttribute("value"));
    }

    [Fact]
    public void AMealThatMayGoAgainstAChildsAllergy_IsFlaggedBeforeServing()
    {
        // Milestone 2.6, task 1: Toddler 1 has a severe peanut allergy.
        store.Day = store.Day with { Menu = [new MenuMeal(MealKind.Lunch, "Peanut butter toast")] };
        time.Advance(TimeSpan.FromHours(2)); // 12:00 in Toronto
        var screen = Render<RoomScreen>();
        screen.Find("button[aria-label='Check in Toddler 1']").Click();
        screen.Find("button[aria-label='Check in Toddler 2']").Click();

        screen.Find("button[aria-label='Report for Toddler 1']").Click();
        Button(screen, "Add an entry").Click();
        var warning = screen.Find("[data-testid=menu-conflict-warning]");
        Assert.Equal("Check before serving: Toddler 1 has a severe allergy, Peanuts (\"peanut\").", warning.TextContent.Trim());
        Assert.Contains("severe", warning.ClassList);

        // Another food on the form: no warning.
        screen.Find("[data-testid=report] [id$='-text']").Change("Apple slices");
        Assert.Empty(screen.FindAll("[data-testid=menu-conflict-warning]"));
        Button(screen, "Cancel").Click();

        // For several children at once, only the one with the allergy is named.
        screen.Find("input[aria-label='Select Toddler 1']").Change(true);
        screen.Find("input[aria-label='Select Toddler 2']").Change(true);
        Button(screen, "Add to the report of selected").Click();
        Assert.Equal(["Check before serving: Toddler 1 has a severe allergy, Peanuts (\"peanut\")."],
            screen.FindAll("[data-testid=menu-conflict-warning]").Select(w => w.TextContent.Trim()));
    }

    [Fact]
    public void AFamilysNewMessages_ShowAsACount_AndOpeningThemShowsTheConversation_AndMarksThemRead()
    {
        // Milestone 1.5, task 1: the tablet shows how many messages each family sent that nobody opened.
        var child = Toddlers[0];
        var at = new DateTimeOffset(2026, 12, 4, 13, 5, 0, TimeSpan.Zero); // 8:05 AM in Toronto
        store.Messages[child.Id] =
        [
            new(Guid.NewGuid(), at, true, "Ana Santos", "Toddler 1 slept badly last night."),
            new(Guid.NewGuid(), at.AddMinutes(2), true, "Ana Santos", "Pickup is at 4 today."),
        ];
        store.Day = store.Day with { Unread = new Dictionary<Guid, int> { [child.Id] = 2 } };
        var screen = Render<RoomScreen>();

        var button = screen.Find("button[aria-label='Messages for Toddler 1 (2 new)']");
        Assert.Equal("2", button.TextContent.Trim());
        Assert.NotNull(button.QuerySelector("svg.envelope"));
        Assert.Contains("unread", button.ClassList);
        var none = screen.Find("button[aria-label='Messages for Toddler 2']");
        Assert.Equal("", none.TextContent);
        Assert.NotNull(none.QuerySelector("svg.envelope"));

        button.Click();
        screen.WaitForAssertion(() => Assert.Equal(2, screen.FindAll("[data-testid=message]").Count));
        Assert.Equal("Messages with Toddler 1's family", screen.Find("[data-testid=messages] h4").TextContent);
        Assert.Equal(
            "Ana Santos (family) Dec 4, 8:05 AM Toddler 1 slept badly last night.",
            Squash(screen.FindAll("[data-testid=message]")[0].TextContent, keepSpaces: true));
        Assert.Equal([child.Id], store.Opened);

        // The server marks them read and tells the screens: the count goes.
        store.Watchers.Single()().GetAwaiter().GetResult();
        screen.WaitForAssertion(() => Assert.Equal("", screen.Find("button[aria-label='Messages for Toddler 1']").TextContent));
        // The conversation stays open, loaded again with the day.
        Assert.Equal(2, screen.FindAll("[data-testid=message]").Count);

        Button(screen, "Close the messages").Click();
        Assert.Empty(screen.FindAll("[data-testid=messages]"));
    }

    [Fact]
    public void AReply_IsSent_AndShows_OrSaysWhyNot()
    {
        var screen = Render<RoomScreen>();
        screen.Find("button[aria-label='Messages for Toddler 2']").Click();
        screen.WaitForAssertion(() => Assert.Equal(
            "No messages yet. A reply here goes to Toddler 2's family by email too.",
            screen.Find("[data-testid=no-messages]").TextContent));

        Button(screen, "Send the reply").Click();
        Assert.Equal("Write a message first.", screen.Find("[data-testid=message-problem]").TextContent);

        var answer = new TaskCompletionSource<ClassroomSaveResult>();
        store.NextMessage = _ => answer.Task;
        screen.Find("textarea").Input("  Toddler 2 ate all of lunch.  ");
        Button(screen, "Send the reply").Click();
        Assert.Equal("Sending…", screen.Find("[data-testid=messages] .actions button").TextContent);
        Assert.True(screen.Find("textarea").HasAttribute("disabled"));
        answer.SetResult(ClassroomSaveResult.Ok);
        screen.WaitForAssertion(() => Assert.Equal("Toddler 2 ate all of lunch.", screen.Find("[data-testid=message-text]").TextContent));
        Assert.Equal("Grace Mensah", screen.Find("[data-testid=message] .who").TextContent);
        Assert.True(string.IsNullOrEmpty(screen.Find("textarea").GetAttribute("value")));

        store.NextMessage = _ => Task.FromResult(ClassroomSaveResult.Refuse("That child's messages aren't yours to see."));
        screen.Find("textarea").Input("Another");
        Button(screen, "Send the reply").Click();
        screen.WaitForAssertion(() => Assert.Equal(
            "The reply wasn't sent: That child's messages aren't yours to see.",
            screen.Find("[data-testid=message-problem]").TextContent));

        store.NextMessage = _ => throw new HttpRequestException("No connection");
        Button(screen, "Send the reply").Click();
        screen.WaitForAssertion(() => Assert.StartsWith(
            "The reply wasn't sent: no connection to the server.",
            screen.Find("[data-testid=message-problem]").TextContent));
        // What was typed stays, to send again.
        Assert.Equal("Another", screen.Find("textarea").GetAttribute("value"));
        Assert.Single(screen.FindAll("[data-testid=message]"));
    }

    [Fact]
    public void AnIncidentReport_OpensForAChildCheckedIn_AsksForWhatItNeeds_AndShowsOnceSaved()
    {
        // Milestone 1.6, task 1.
        var screen = Render<RoomScreen>();
        Assert.Empty(screen.FindAll("button[aria-label='Log an incident for Toddler 1']"));
        screen.Find("button[aria-label='Check in Toddler 1']").Click();
        screen.Find("button[aria-label='Log an incident for Toddler 1']").Click();

        Assert.Equal("Incident report for Toddler 1", screen.Find("[data-testid=incident-form] h4").TextContent);
        Assert.Empty(screen.FindAll("[data-testid=incidents-today]"));
        // It starts at the tablet's time now, in the room the tablet shows.
        Assert.Equal("10:00", Field(screen, "time").GetAttribute("value"));
        Assert.Equal("Busy Bees", Field(screen, "location").GetAttribute("value"));

        Button(screen, "Save the incident report").Click();
        Assert.Equal("Say what happened.", screen.Find("[data-testid=incident-problem]").TextContent);
        Field(screen, "what").Change("  Bumped heads with a friend at the block table. ");
        Field(screen, "injury").Change("Red mark on the forehead");
        Button(screen, "Save the incident report").Click();
        Assert.Equal("Say what first aid was given for the injury, or write that none was needed.", screen.Find("[data-testid=incident-problem]").TextContent);
        Field(screen, "first-aid").Change("Cold pack for ten minutes");
        Field(screen, "told").Change("Sam, the room lead");
        Field(screen, "time").Change("09:40");

        var answer = new TaskCompletionSource<ClassroomSaveResult>();
        store.NextIncident = _ => answer.Task;
        Button(screen, "Save the incident report").Click();
        Assert.Equal("Saving…", screen.Find("[data-testid=incident-form] .actions button").TextContent);
        Assert.True(Field(screen, "what").HasAttribute("disabled"));
        answer.SetResult(ClassroomSaveResult.Ok);

        screen.WaitForAssertion(() => Assert.Empty(screen.FindAll("[data-testid=incident-form]")));
        Assert.Equal(
            "Incident report saved for Toddler 1. A director can see it on Toddler 1's page in the office.",
            screen.Find("[data-testid=room-message]").TextContent);
        var saved = Assert.Single(store.SavedIncidents);
        Assert.Equal(
            (Toddlers[0].Id, new DateTimeOffset(2026, 12, 4, 14, 40, 0, TimeSpan.Zero), "Busy Bees", "Bumped heads with a friend at the block table.",
                "Red mark on the forehead", "Cold pack for ten minutes", "Sam, the room lead"),
            (saved.ChildId, saved.OccurredAtUtc, saved.Location, saved.WhatHappened, saved.Injury, saved.FirstAid, saved.WhoWasTold));

        // Opened again, the form shows what is already logged today, to not log it twice: once the day is loaded again.
        screen.Find("button[aria-label='Log an incident for Toddler 1']").Click();
        screen.WaitForAssertion(() => Assert.Equal(
            "9:40 AM Busy Bees: Bumped heads with a friend at the block table. (Grace Mensah)",
            Squash(screen.Find("[data-testid=incident-today]").TextContent, keepSpaces: true)));
        Button(screen, "Cancel").Click();
        Assert.Empty(screen.FindAll("[data-testid=incident-form]"));
    }

    [Fact]
    public void AnIncidentReportNotSaved_SaysWhy_KeepsWhatWasTyped_AndIsSentAgainWithTheSameId()
    {
        var screen = Render<RoomScreen>();
        screen.Find("button[aria-label='Check in Toddler 2']").Click();
        screen.Find("button[aria-label='Log an incident for Toddler 2']").Click();
        Field(screen, "what").Change("Pinched a finger in the cubby door.");
        Field(screen, "time").Change("10:30");
        Button(screen, "Save the incident report").Click();
        Assert.Equal("That time is later than now. Choose when it happened.", screen.Find("[data-testid=incident-problem]").TextContent);
        Field(screen, "time").Change("09:55");

        var ids = new List<Guid>();
        store.NextIncident = incident =>
        {
            ids.Add(incident.Id);
            return Task.FromResult(ClassroomSaveResult.Refuse("Toddler 2 wasn't checked in on December 4, so the incident can't be logged for that day."));
        };
        Button(screen, "Save the incident report").Click();
        screen.WaitForAssertion(() => Assert.Equal(
            "The incident report wasn't saved: Toddler 2 wasn't checked in on December 4, so the incident can't be logged for that day.",
            screen.Find("[data-testid=incident-problem]").TextContent));

        store.NextIncident = incident =>
        {
            ids.Add(incident.Id);
            throw new HttpRequestException("No connection");
        };
        Button(screen, "Save the incident report").Click();
        screen.WaitForAssertion(() => Assert.Equal(
            "The incident report wasn't saved: no connection to the server. Incident reports need a connection; try again when it's back.",
            screen.Find("[data-testid=incident-problem]").TextContent));
        Assert.Equal("Pinched a finger in the cubby door.", Field(screen, "what").GetAttribute("value"));
        Assert.Empty(store.SavedIncidents);

        store.NextIncident = incident =>
        {
            ids.Add(incident.Id);
            return Task.FromResult(ClassroomSaveResult.Ok);
        };
        Button(screen, "Save the incident report").Click();
        screen.WaitForAssertion(() => Assert.Single(store.SavedIncidents));
        Assert.Equal(3, ids.Count);
        Assert.Single(ids.Distinct());
        Assert.Equal((ids[0], (string?)null, (string?)null), (store.SavedIncidents[0].Id, store.SavedIncidents[0].Injury, store.SavedIncidents[0].FirstAid));
    }

    [Fact]
    public void Medication_IsGivenOnlyAgainstAnAuthorization_ChosenWhenThereAreTwo_AndShowsOnceSaved()
    {
        // Milestone 1.6, task 5. Toddler 2's family authorized two medications; Toddler 1's none.
        var amoxicillin = new ClassroomMedication(Guid.NewGuid(), Toddlers[1].Id, "Amoxicillin", "5 mL", [new TimeOnly(9, 0), new TimeOnly(13, 30)], "With food");
        var salbutamol = new ClassroomMedication(Guid.NewGuid(), Toddlers[1].Id, "Salbutamol inhaler", "2 puffs", [new TimeOnly(12, 0)], null);
        store.Day = store.Day with { DayMedications = [amoxicillin, salbutamol] };
        var screen = Render<RoomScreen>();
        Assert.Empty(screen.FindAll("button[aria-label='Medication for Toddler 1']"));
        screen.Find("button[aria-label='Check in Toddler 1']").Click();
        screen.Find("button[aria-label='Medication for Toddler 1']").Click();
        Assert.Equal(
            "No medication is authorized for Toddler 1 today, so none can be given. A guardian authorizes medication on the family pages.",
            screen.Find("[data-testid=no-medication]").TextContent);
        Assert.DoesNotContain(screen.FindAll("button"), b => b.TextContent.Trim() == "Record the dose");
        Button(screen, "Close").Click();
        Assert.Empty(screen.FindAll("[data-testid=medication-form]"));

        screen.Find("button[aria-label='Check in Toddler 2']").Click();
        screen.Find("button[aria-label='Medication for Toddler 2']").Click();
        Assert.Equal(
            ["Amoxicillin: 5 mL at 9:00 AM and 1:30 PM", "Salbutamol inhaler: 2 puffs at 12:00 PM"],
            screen.FindAll("[data-testid=medication-authorization] label").Select(l => Squash(l.TextContent, keepSpaces: true)));
        Assert.Equal("10:00", screen.Find("[data-testid=medication-form] [id$='-time']").GetAttribute("value"));
        Button(screen, "Record the dose").Click();
        Assert.Equal("Choose which medication was given.", screen.Find("[data-testid=medication-form-problem]").TextContent);
        screen.FindAll("[data-testid=medication-authorization] input[type=radio]")[0].Change(true);
        screen.Find("[data-testid=medication-form] [id$='-time']").Change("10:30");
        Button(screen, "Record the dose").Click();
        Assert.Equal("That time is later than now. Choose when it was given.", screen.Find("[data-testid=medication-form-problem]").TextContent);
        screen.Find("[data-testid=medication-form] [id$='-time']").Change("09:05");
        screen.Find("[data-testid=medication-form] [id$='-note']").Change("  Took it all ");

        var ids = new List<Guid>();
        store.NextDose = dose =>
        {
            ids.Add(dose.Id);
            return Task.FromResult(ClassroomSaveResult.Refuse("No medication is authorized for Toddler 2 on December 4: give medication only with a guardian's written authorization."));
        };
        Button(screen, "Record the dose").Click();
        screen.WaitForAssertion(() => Assert.Equal(
            "The dose wasn't saved: No medication is authorized for Toddler 2 on December 4: give medication only with a guardian's written authorization.",
            screen.Find("[data-testid=medication-form-problem]").TextContent));
        store.NextDose = dose =>
        {
            ids.Add(dose.Id);
            throw new HttpRequestException("No connection");
        };
        Button(screen, "Record the dose").Click();
        screen.WaitForAssertion(() => Assert.Equal(
            "The dose wasn't saved: no connection to the server. Medication needs a connection; try again when it's back.",
            screen.Find("[data-testid=medication-form-problem]").TextContent));
        Assert.Empty(store.SavedDoses);

        var answer = new TaskCompletionSource<ClassroomSaveResult>();
        store.NextDose = dose =>
        {
            ids.Add(dose.Id);
            return answer.Task;
        };
        Button(screen, "Record the dose").Click();
        Assert.Equal("Saving…", screen.Find("[data-testid=medication-form] .actions button").TextContent);
        answer.SetResult(ClassroomSaveResult.Ok);
        screen.WaitForAssertion(() => Assert.Empty(screen.FindAll("[data-testid=medication-form]")));
        Assert.Equal("Dose saved for Toddler 2: Amoxicillin, 5 mL at 9:05 AM.", screen.Find("[data-testid=room-message]").TextContent);
        var saved = Assert.Single(store.SavedDoses);
        Assert.Equal((Toddlers[1].Id, amoxicillin.Id, new DateTimeOffset(2026, 12, 4, 14, 5, 0, TimeSpan.Zero), "Took it all"),
            (saved.ChildId, saved.AuthorizationId, saved.GivenAtUtc, saved.Note));
        // The same dose, sent three times, kept one id.
        Assert.Equal(3, ids.Count);
        Assert.Single(ids.Distinct());

        // Opened again, the form shows what was given today, to not give it twice.
        screen.Find("button[aria-label='Medication for Toddler 2']").Click();
        Assert.Equal("Given at 9:05 AM by Grace Mensah: Took it all", Squash(screen.Find("[data-testid=dose-today]").TextContent, keepSpaces: true));
    }

    private static AngleSharp.Dom.IElement Field(IRenderedComponent<RoomScreen> screen, string part) =>
        screen.Find($"[data-testid=incident-form] [id$='-{part}']");

    private static AngleSharp.Dom.IElement Button(IRenderedComponent<RoomScreen> screen, string text) =>
        screen.FindAll("button").Single(b => b.TextContent.Trim() == text);

    [Fact]
    public void AChildsCard_SaysThatItIsOpen_WhileSomethingAboutThemIs()
    {
        // An open card is as wide as the list. It goes by the card's class: the browser of a tablet that was never
        // updated can't tell what is in a card.
        Expect(new Dictionary<int, DayVisit[]> { [1] = FromHalfPastEight });
        store.Day = WithPlans(store.Day);
        var screen = Render<RoomScreen>();

        void OpensAndCloses(string button)
        {
            screen.Find($"button[aria-label='{button}']").Click();
            var open = Assert.Single(screen.FindAll(".child-row.open"));
            Assert.Equal("Toddler 1", open.QuerySelector("[data-testid=child-name]")!.TextContent);
            Assert.Contains(open.Children, part => part.ClassList.Contains("panel"));

            screen.Find($"button[aria-label='{button}']").Click();
            Assert.Empty(screen.FindAll(".child-row.open, .child-row > .panel"));
        }

        Assert.Empty(screen.FindAll(".child-row.open"));
        Assert.All(["Plan for Toddler 1", "Messages for Toddler 1", "Find out about Toddler 1"], OpensAndCloses);

        screen.Find("button[aria-label='Check in Toddler 1']").Click();
        Assert.Equal("child-row here", screen.FindAll("[data-testid=child-row]")[0].ClassName);
        Assert.All(["Check out Toddler 1", "Report for Toddler 1", "Log an incident for Toddler 1", "Medication for Toddler 1"], OpensAndCloses);
    }

    [Fact]
    public void InTheApp_EachEntryIsKeptOnTheDevice_UntilTheServerHasIt()
    {
        // Milestone 1.7, task 4: the queue survives the app stopping.
        var copy = new MemoryDeviceCopy();
        Services.AddSingleton<IClassroomDeviceCopy>(copy);
        store.Next = _ => throw new HttpRequestException("No connection");
        var screen = Render<RoomScreen>();
        Assert.NotNull(copy.Day);
        Assert.Equal(time.GetUtcNow(), copy.LoadedAtUtc);

        screen.Find("button[aria-label='Check in Toddler 1']").Click();
        screen.Find("button[aria-label='Check in Toddler 2']").Click();
        screen.WaitForAssertion(() => Assert.Equal([Toddlers[0].Id, Toddlers[1].Id], copy.Queue.Select(q => q.Entry!.ChildId!.Value)));
        Assert.All(copy.Queue, q => Assert.Equal(time.GetUtcNow(), q.AddedAtUtc));
        Assert.Equal(
            "No connection: ratio based on this tablet only. Check-ins and sign-ins on other tablets since 10:00 AM aren't counted.",
            Squash(screen.Find("[data-testid=ratio-offline]").TextContent, keepSpaces: true));

        store.Next = null;
        time.Advance(RoomScreen.RetryAfter);
        time.Tick();
        screen.WaitForAssertion(() => Assert.Empty(copy.Queue));
        Assert.Equal(2, store.Saved.Count);
        // The day kept on the device is the one loaded after they were saved.
        screen.WaitForAssertion(() => Assert.Equal(2, copy.Day!.Events.Count));
        Assert.Equal(time.GetUtcNow(), copy.LoadedAtUtc);
        Assert.Empty(screen.FindAll("[data-testid=ratio-offline]"));
    }

    [Fact]
    public void StartingWithNoConnection_TheAppWorksFromTodaysCopy_WithTheRatioFromThisTabletOnly()
    {
        var signIn = new ClassroomEntry(Guid.NewGuid(), AttendanceKind.StaffSignedIn, time.GetUtcNow().AddHours(-2), StaffMemberId: Grace.Id, RoomId: BusyBees.Id);
        var checkIn = new ClassroomEntry(Guid.NewGuid(), AttendanceKind.ChildCheckedIn, time.GetUtcNow().AddMinutes(-10), ChildId: Toddlers[0].Id, RoomId: BusyBees.Id);
        var copy = new MemoryDeviceCopy
        {
            Day = store.Day with { Events = [signIn.ToRecord(signIn.OccurredAtUtc)] },
            LoadedAtUtc = time.GetUtcNow().AddMinutes(-18), // 9:42 AM in Toronto
            Queue = [new(checkIn.OccurredAtUtc, checkIn)],
        };
        Services.AddSingleton<IClassroomDeviceCopy>(copy);
        store.Saved.Add(signIn);
        store.FailLoads = 1;
        store.Next = _ => throw new HttpRequestException("No connection");

        var screen = Render<RoomScreen>();

        Assert.Equal(2, screen.FindAll("[data-testid=room-tab]").Count);
        Assert.Equal("1 child here · 1 staff member counting · 1 needed", screen.Find("[data-testid=ratio-summary]").TextContent.Trim());
        Assert.Equal(
            "No connection: ratio based on this tablet only. Check-ins and sign-ins on other tablets since 9:42 AM aren't counted.",
            Squash(screen.Find("[data-testid=ratio-offline]").TextContent, keepSpaces: true));
        Assert.Equal("Not saved yet: waiting for the connection", screen.Find("[data-testid=not-saved]").TextContent);
        Assert.Single(store.Saved);

        // The connection comes back: the kept entry goes with its own time, and the notice goes.
        store.Next = null;
        time.Advance(RoomScreen.RetryAfter);
        time.Tick();
        screen.WaitForAssertion(() => Assert.Empty(screen.FindAll("[data-testid=ratio-offline]")));
        Assert.Equal([signIn.Id, checkIn.Id], store.Saved.Select(e => e.Id));
        Assert.Equal(checkIn.OccurredAtUtc, store.Saved[1].OccurredAtUtc);
        Assert.Empty(copy.Queue);
        Assert.Empty(screen.FindAll("[data-testid=not-saved]"));
    }

    [Fact]
    public void TheWholeCentresAllergies_OpenFromAnyRoom()
    {
        // Gaps in the plan, task 10: with nobody on the list there is no button.
        store.Day = store.Day with { Children = Toddlers.Skip(1).ToList() };
        var screen = Render<RoomScreen>();
        Assert.Empty(screen.FindAll("[data-testid=allergies-button]"));

        var infant = new ClassroomChild(Guid.NewGuid(), "Infant 1", TinySteps.Id, new DateOnly(2026, 5, 1),
            [new Alaga.Shared.Children.HealthBadge("No pork", false, "Dietary need"), new Alaga.Shared.Children.HealthBadge("Asthma", false, "Medical condition", IsMedical: true)]);
        store.Day = store.Day with { Children = [.. Toddlers, infant] };
        store.ChangedElsewhereAsync(new ClassroomEntry(Guid.NewGuid(), AttendanceKind.ChildCheckedIn, time.GetUtcNow(), ChildId: Toddlers[1].Id, RoomId: BusyBees.Id)).GetAwaiter().GetResult();
        screen.WaitForAssertion(() => Assert.Equal("false", screen.Find("[data-testid=allergies-button]").GetAttribute("aria-expanded")));
        Assert.Empty(screen.FindAll("[data-testid=allergies-panel]"));
        screen.Find("[data-testid=allergies-button]").Click();

        Assert.Equal("Allergies and food restrictions: Sunrise Main Street", screen.Find("#allergies-heading").TextContent);
        Assert.Equal("As this tablet had them at 10:00 AM.", screen.Find("[data-testid=allergies-as-of]").TextContent);
        Assert.Equal(["Busy Bees", "Tiny Steps"], screen.FindAll("[data-testid=allergies-room]").Select(r => r.TextContent));
        Assert.Equal(["Toddler 1 Allergy: Peanuts (severe)", "Infant 1 Dietary need: No pork"], AllergyLines(screen));
        Assert.Equal(["Allergy: Peanuts (severe)"], screen.FindAll("[data-testid=allergies-child] .severe").Select(s => s.TextContent));

        // In the other room, its own children come first.
        screen.FindAll("[data-testid=room-tab]")[1].Click();
        screen.WaitForAssertion(() => Assert.Equal(["Tiny Steps", "Busy Bees"], screen.FindAll("[data-testid=allergies-room]").Select(r => r.TextContent)));
        Button(screen, "Close").Click();
        Assert.Empty(screen.FindAll("[data-testid=allergies-panel]"));
    }

    [Fact]
    public void TheAllergies_OpenWithNoConnection_AlsoFromYesterdaysCopy()
    {
        // The copy is from a version of the app that didn't know which badge is a medical condition.
        Services.AddSingleton<IClassroomDeviceCopy>(new MemoryDeviceCopy
        {
            Day = store.Day with { Date = new DateOnly(2026, 12, 3) },
            LoadedAtUtc = new DateTimeOffset(2026, 12, 3, 22, 30, 0, TimeSpan.Zero), // 5:30 PM in Toronto
        });
        store.FailLoads = 1;

        var screen = Render<RoomScreen>();
        Assert.Single(screen.FindAll("[data-testid=room-load-error]"));
        screen.Find("[data-testid=allergies-button]").Click();
        Assert.Equal("As this tablet had them on December 3, 2026 at 5:30 PM.", screen.Find("[data-testid=allergies-as-of]").TextContent);
        Assert.Equal(["Toddler 1 Allergy: Peanuts (severe)"], AllergyLines(screen));

        // Once the connection is back, today's take their place, and the panel stays open.
        screen.Find("[data-testid=room-load-error] button").Click();
        screen.WaitForAssertion(() => Assert.Equal("As this tablet had them at 10:00 AM.", screen.Find("[data-testid=allergies-as-of]").TextContent));
    }

    private static IEnumerable<string> AllergyLines(IRenderedComponent<RoomScreen> screen) =>
        screen.FindAll("[data-testid=allergies-child]").Select(c => string.Join(" ", c.QuerySelectorAll(".name, .items span").Select(s => s.TextContent)));

    /// <summary>An Alberta centre's day, with an emergency record for each of the toddlers and for a child with no room yet.</summary>
    private ClassroomDay AlbertaDay()
    {
        EmergencyRecord Record(Guid id, string name, IReadOnlyList<EmergencyPerson>? never = null) => new(
            id, name, null, new DateOnly(2025, 4, 1), null,
            [new EmergencyPerson("Ana Santos", "Mother", "403-555-0101")], [new EmergencyPerson("Ben Okafor", "Neighbour", null)],
            [new EmergencyHealthNote("Allergy", "Peanuts", true, "EpiPen in the red bag")], null, never ?? []);
        var noRoom = new ClassroomChild(Guid.NewGuid(), "Zoe Test", null, new DateOnly(2025, 4, 9), []);
        return store.Day! with
        {
            CentreName = "Sunrise Calgary",
            TimeZoneId = "America/Edmonton",
            Rooms = [BusyBees with { AgeGroup = AgeGroup.DayCare19MonthsTo2Years, LicensedCapacity = 12 }, TinySteps with { AgeGroup = AgeGroup.Infant12To18Months, LicensedCapacity = 8 }],
            Children = [.. Toddlers, noRoom],
            Rules = GuardRuleBook.ToGuardRules(AlbertaRules.Pack2021, AlbertaRules.Ratios2021),
            EmergencyRecords =
            [
                .. Toddlers.Select((t, i) => Record(t.Id, $"{t.Name} Santos", i == 1 ? [new EmergencyPerson("Daniel Santos", "Father", null, MayNotPickUp: true)] : null)),
                Record(noRoom.Id, "Zoe Test"),
            ],
        };
    }

    private static IEnumerable<string> EmergencyNames(IRenderedComponent<RoomScreen> screen) =>
        screen.FindAll("[data-testid=emergency-record] .name").Select(n => n.TextContent);

    /// <summary>A record's texts, one for each line it shows.</summary>
    private static IEnumerable<string> EmergencyLines(AngleSharp.Dom.IElement record) =>
        record.QuerySelectorAll(".child > *, p.warning, dt, dd > p:not(:has(.todo)), dd > p:has(.todo) > span").Select(e => Squash(e.TextContent, keepSpaces: true));

    [Fact]
    public void AnAlbertaCentresEmergencyRecords_OpenFromTheRoom_WithTheChildrenInItFirst()
    {
        // Alberta plan, task 8. 10:00 AM in Toronto is 9:00 AM in Calgary by the year-round clock (UTC-6).
        store.Day = AlbertaDay();
        var screen = Render<RoomScreen>();
        screen.Find("button[aria-label='Check in Toddler 5']").Click();
        screen.Find("button[aria-label='Check in Toddler 3']").Click();
        screen.WaitForAssertion(() => Assert.Equal(2, store.Saved.Count));
        Assert.Empty(screen.FindAll("[data-testid=emergency-panel]"));
        Assert.Equal("false", screen.Find("[data-testid=emergency-button]").GetAttribute("aria-expanded"));

        screen.Find("[data-testid=emergency-button]").Click();

        Assert.Equal("true", screen.Find("[data-testid=emergency-button]").GetAttribute("aria-expanded"));
        Assert.Equal("Emergency records: Busy Bees", screen.Find("#emergency-heading").TextContent);
        Assert.Equal(["Ambulance, fire or police 911", "Poison control centre 1-800-332-1414"],
            screen.FindAll("[data-testid=emergency-numbers] li").Select(n => Squash(n.TextContent, keepSpaces: true)));
        Assert.Equal("As this tablet had them at 9:00 AM.", screen.Find("[data-testid=emergency-as-of]").TextContent);
        Assert.Equal(["In the room now (2)", "Not in the room now (5)"], screen.FindAll("[data-testid=emergency-group]").Select(g => g.TextContent));
        Assert.Equal(
            ["Toddler 3 Santos", "Toddler 5 Santos", "Toddler 1 Santos", "Toddler 2 Santos", "Toddler 4 Santos", "Toddler 6 Santos", "Toddler 7 Santos"],
            EmergencyNames(screen));
        Assert.Equal(
            [
                "Toddler 3 Santos", "Born April 1, 2025", "Parents", "Ana Santos (Mother) 403-555-0101", "Emergency contacts", "Ben Okafor (Neighbour) No phone number on file",
                "Allergies and health", "Allergy: Peanuts (severe)", "EpiPen in the red bag",
            ],
            EmergencyLines(screen.FindAll("[data-testid=emergency-record]")[0]));
        Assert.Equal("⛔ Never release to Daniel Santos (Father)", Squash(screen.Find("[data-testid=emergency-never-release]").TextContent, keepSpaces: true));

        // Another room has none of its own, and shows who is in it.
        screen.FindAll("[data-testid=room-tab]")[1].Click();
        screen.WaitForAssertion(() => Assert.Equal("Emergency records: Tiny Steps", screen.Find("#emergency-heading").TextContent));
        Assert.Equal(["In the room now (0)"], screen.FindAll("[data-testid=emergency-group]").Select(g => g.TextContent));

        Button(screen, "Close").Click();
        Assert.Empty(screen.FindAll("[data-testid=emergency-panel]"));
    }

    [Fact]
    public void TheEmergencyRecords_OpenWithNoConnection_FromTheCopyOnTheDevice()
    {
        var checkIn = new ClassroomEntry(Guid.NewGuid(), AttendanceKind.ChildCheckedIn, time.GetUtcNow().AddHours(-1), ChildId: Toddlers[1].Id, RoomId: BusyBees.Id);
        Services.AddSingleton<IClassroomDeviceCopy>(new MemoryDeviceCopy
        {
            Day = AlbertaDay() with { Events = [checkIn.ToRecord(checkIn.OccurredAtUtc)] },
            LoadedAtUtc = time.GetUtcNow().AddMinutes(-18), // 8:42 AM in Calgary
        });
        store.FailLoads = 1;
        store.Next = _ => throw new HttpRequestException("No connection");

        var screen = Render<RoomScreen>();
        Assert.Single(screen.FindAll("[data-testid=ratio-offline]"));
        screen.Find("[data-testid=emergency-button]").Click();

        Assert.Equal("As this tablet had them at 8:42 AM.", screen.Find("[data-testid=emergency-as-of]").TextContent);
        Assert.Equal(7, screen.FindAll("[data-testid=emergency-record]").Count);
        Assert.Equal("Toddler 2 Santos", EmergencyNames(screen).First());
        Assert.Contains("403-555-0101", screen.Find("[data-testid=emergency-record]").TextContent, StringComparison.Ordinal);
    }

    [Fact]
    public void WithNoConnectionSinceYesterday_TheEmergencyRecordsStillOpen_RoomByRoom()
    {
        Services.AddSingleton<IClassroomDeviceCopy>(new MemoryDeviceCopy
        {
            Day = AlbertaDay() with { Date = new DateOnly(2026, 12, 3) },
            LoadedAtUtc = new DateTimeOffset(2026, 12, 3, 23, 30, 0, TimeSpan.Zero), // 5:30 PM in Calgary
        });
        store.FailLoads = 1;

        var screen = Render<RoomScreen>();
        Assert.Single(screen.FindAll("[data-testid=room-load-error]"));
        screen.Find("[data-testid=emergency-button]").Click();

        Assert.Equal("Emergency records: Sunrise Calgary", screen.Find("#emergency-heading").TextContent);
        Assert.Equal("As this tablet had them on December 3, 2026 at 5:30 PM.", screen.Find("[data-testid=emergency-as-of]").TextContent);
        Assert.Equal(["Busy Bees (7)", "No room yet (1)"], screen.FindAll("[data-testid=emergency-group]").Select(g => g.TextContent));
        Assert.Equal(8, screen.FindAll("[data-testid=emergency-record]").Count);

        // Once the connection is back, the room's own take their place.
        store.Day = AlbertaDay();
        screen.Find("[data-testid=room-load-error] button").Click();
        screen.WaitForAssertion(() => Assert.Equal("Emergency records: Busy Bees", screen.Find("#emergency-heading").TextContent));
    }

    [Fact]
    public void AnOntarioCentresTablet_HasNoEmergencyRecords_WithAConnectionOrWithout()
    {
        Services.AddSingleton<IClassroomDeviceCopy>(new MemoryDeviceCopy { Day = store.Day with { Date = new DateOnly(2026, 12, 3) }, LoadedAtUtc = time.GetUtcNow().AddDays(-1) });
        store.FailLoads = 1;

        var screen = Render<RoomScreen>();
        Assert.Single(screen.FindAll("[data-testid=room-load-error]"));
        Assert.Empty(screen.FindAll("[data-testid=emergency-button]"));

        screen.Find("[data-testid=room-load-error] button").Click();
        screen.WaitForAssertion(() => Assert.Equal(2, screen.FindAll("[data-testid=room-tab]").Count));
        Assert.Empty(screen.FindAll("[data-testid=emergency-button]"));
    }

    [Fact]
    public void InFrench_TheEmergencyRecordsReadInFrench()
    {
        store.Day = AlbertaDay();
        var (top, second) = Alaga.Web.Localization.Languages.In("fr", () =>
        {
            var screen = Render<RoomScreen>();
            screen.Find("[data-testid=emergency-button]").Click();
            var texts = screen.FindAll("[data-testid=emergency-button], #emergency-heading, [data-testid=emergency-numbers] li, [data-testid=emergency-as-of], [data-testid=emergency-group], [data-testid=emergency-panel] button")
                .Select(e => Squash(e.TextContent, keepSpaces: true)).ToList();
            return (texts, EmergencyLines(screen.FindAll("[data-testid=emergency-record]")[1]).ToList());
        });

        Assert.Equal(
            [
                "Dossiers d'urgence", "Dossiers d'urgence : Busy Bees", "Fermer", "Ambulance, pompiers ou police 911", "Centre antipoison 1-800-332-1414", "Tels que cette tablette les avait à 9 h 00.",
                "Dans la salle en ce moment (0)", "Pas dans la salle en ce moment (7)",
            ],
            top);
        Assert.Equal(
            [
                "Toddler 2 Santos", "Né(e) le 1er avril 2025", "⛔ Ne jamais confier à Daniel Santos (Father)", "Parents ou tuteurs", "Ana Santos (Mother) 403-555-0101",
                "Contacts d'urgence", "Ben Okafor (Neighbour) Aucun numéro de téléphone au dossier", "Allergies et santé", "Allergy : Peanuts (grave)", "EpiPen in the red bag",
            ],
            second);
    }

    /// <summary>
    /// A day with two outings of Busy Bees. The library, that day: the first and third toddler may go, the
    /// second's family said no, and nobody answered for the others. The playground, regularly: the first
    /// toddler's year ended the day before, and the second's ends that day.
    /// </summary>
    private ClassroomDay WithOutings(ClassroomDay day)
    {
        OutingAnswer Signed(bool mayGo, DateOnly on) => new(mayGo, on, time.GetUtcNow(), "Ana Santos", "Mother");
        var lastYear = day.Date.AddYears(-1);
        return day with
        {
            Outings =
            [
                new ClassroomOuting(
                    Guid.NewGuid(),
                    new OutingPlan(OutingKind.OneDay, "Public library", "Story time", day.Date, new(10, 30), new(11, 45), null, "On foot, 10 minutes", "3 staff for 7 children", "416-555-0140"),
                    [BusyBees.Id],
                    new Dictionary<Guid, OutingAnswer>
                    {
                        [Toddlers[0].Id] = Signed(true, day.Date), [Toddlers[1].Id] = Signed(false, day.Date), [Toddlers[2].Id] = Signed(true, lastYear),
                    }),
                new ClassroomOuting(
                    Guid.NewGuid(),
                    new OutingPlan(OutingKind.Regular, "Playground", "Free play", null, null, null, "Most mornings", "On foot, 5 minutes", "The usual staff", "416-555-0140", "Bring a hat"),
                    [BusyBees.Id],
                    new Dictionary<Guid, OutingAnswer> { [Toddlers[0].Id] = Signed(true, lastYear), [Toddlers[1].Id] = Signed(true, lastYear.AddDays(1)) }),
            ],
        };
    }

    /// <summary>What the panel says about an outing: its title, who may go, and who stays and why.</summary>
    private static (string Title, IEnumerable<string> Goes, IEnumerable<string> Stays) OutingOnTablet(AngleSharp.Dom.IElement outing) =>
        (string.Join(" | ", outing.QuerySelectorAll("h4 > span").Select(s => s.TextContent)), OutingNames(outing, "goes"), OutingNames(outing, "stays"));

    private static IEnumerable<string> OutingNames(AngleSharp.Dom.IElement outing, string list) =>
        outing.QuerySelectorAll($"[data-testid=outing-{list}-heading], [data-testid=outing-{list}] li").Select(e => Squash(e.TextContent, keepSpaces: true));

    [Fact]
    public void ARoomsOutings_OpenOnTheTablet_WithWhoMayGo_AndWhyTheOthersStay()
    {
        store.Day = WithOutings(store.Day);
        var screen = Render<RoomScreen>();
        screen.Find("button[aria-label='Check in Toddler 1']").Click();
        screen.Find("button[aria-label='Check in Toddler 2']").Click();
        screen.WaitForAssertion(() => Assert.Equal(2, store.Saved.Count));
        Assert.Equal(("Outing today", "false"), (screen.Find("[data-testid=outings-button]").TextContent, screen.Find("[data-testid=outings-button]").GetAttribute("aria-expanded")));
        Assert.Empty(screen.FindAll("[data-testid=outings-panel]"));

        screen.Find("[data-testid=outings-button]").Click();

        Assert.Equal("true", screen.Find("[data-testid=outings-button]").GetAttribute("aria-expanded"));
        Assert.Equal("Outings: Busy Bees", screen.Find("#outings-heading").TextContent);
        Assert.Equal("As of 10:00 AM on this tablet.", screen.Find("[data-testid=outings-as-of]").TextContent);
        // Ontario's tablets hold no emergency records to take along.
        Assert.Empty(screen.FindAll("[data-testid=outings-take-records]"));
        var outings = screen.FindAll("[data-testid=outing]").Select(OutingOnTablet).ToList();
        Assert.Equal(2, outings.Count);
        // A consent to one day is good on that day, however long before it was signed.
        Assert.Equal("Public library, Friday, December 4 | Today", outings[0].Title);
        Assert.Equal(["May go (2)", "Toddler 1", "Toddler 3 (not here now)"], outings[0].Goes);
        Assert.Equal(
            [
                "Stay at the centre (5)", "Toddler 2: the family said no", "Toddler 4: no answer yet (not here now)", "Toddler 5: no answer yet (not here now)",
                "Toddler 6: no answer yet (not here now)", "Toddler 7: no answer yet (not here now)",
            ],
            outings[0].Stays);
        Assert.Equal("Playground", outings[1].Title);
        Assert.Equal(["May go (1)", "Toddler 2"], outings[1].Goes);
        Assert.Equal(["Stay at the centre (6)", "Toddler 1: consent ended on December 3, 2026"], outings[1].Stays.Take(2));
        Assert.Equal(
            ["Where Playground", "How often Most mornings", "What they do Free play", "How they get there On foot, 5 minutes", "Who watches them The usual staff", "How to reach staff 416-555-0140", "Good to know Bring a hat"],
            screen.FindAll("[data-testid=outing]")[1].QuerySelectorAll("dt").Select(d => $"{d.TextContent} {d.NextElementSibling!.TextContent}"));

        // The other room goes nowhere.
        screen.FindAll("[data-testid=room-tab]")[1].Click();
        Assert.Empty(screen.FindAll("[data-testid=outings-button], [data-testid=outings-panel]"));
        screen.FindAll("[data-testid=room-tab]")[0].Click();
        Button(screen, "Close").Click();
        Assert.Empty(screen.FindAll("[data-testid=outings-panel]"));
    }

    [Fact]
    public void AnOutingOnADayToCome_SaysNothingOfWhoIsHere()
    {
        var day = WithOutings(store.Day);
        store.Day = day with { Outings = [day.Outings![0] with { Plan = day.Outings[0].Plan with { Day = day.Date.AddDays(3) } }] };
        var screen = Render<RoomScreen>();

        Assert.Equal("Outings", screen.Find("[data-testid=outings-button]").TextContent);
        screen.Find("[data-testid=outings-button]").Click();

        var (title, goes, _) = OutingOnTablet(screen.Find("[data-testid=outing]"));
        Assert.Equal("Public library, Monday, December 7", title);
        Assert.Equal(["May go (2)", "Toddler 1", "Toddler 3"], goes);
    }

    [Fact]
    public void TheOutings_OpenWithNoConnection_FromTheCopyOnTheDevice()
    {
        Services.AddSingleton<IClassroomDeviceCopy>(new MemoryDeviceCopy { Day = WithOutings(AlbertaDay()), LoadedAtUtc = time.GetUtcNow().AddMinutes(-18) }); // 8:42 AM in Calgary
        store.FailLoads = 1;

        var screen = Render<RoomScreen>();
        Assert.Single(screen.FindAll("[data-testid=ratio-offline]"));
        screen.Find("[data-testid=outings-button]").Click();

        Assert.Equal("As of 8:42 AM on this tablet.", screen.Find("[data-testid=outings-as-of]").TextContent);
        // Alta. Reg. 143/2008, Schedule 1, s. 4(2): a staff member takes the emergency records along.
        Assert.Equal("Take the emergency records along: they open with the button above.", screen.Find("[data-testid=outings-take-records]").TextContent);
        Assert.Equal(["May go (2)", "Toddler 1 (not here now)", "Toddler 3 (not here now)"], OutingOnTablet(screen.FindAll("[data-testid=outing]")[0]).Goes);
    }

    [Fact]
    public void InFrench_TheOutingsReadInFrench()
    {
        store.Day = WithOutings(AlbertaDay());
        var (button, texts, library, playground) = Alaga.Web.Localization.Languages.In("fr", () =>
        {
            var screen = Render<RoomScreen>();
            var name = screen.Find("[data-testid=outings-button]").TextContent;
            screen.Find("[data-testid=outings-button]").Click();
            var outings = screen.FindAll("[data-testid=outing]").Select(OutingOnTablet).Select(o => (o.Title, Goes: o.Goes.ToList(), Stays: o.Stays.ToList())).ToList();
            return (name, screen.FindAll("#outings-heading, [data-testid=outings-as-of], [data-testid=outings-take-records], [data-testid=outing] dt").Select(e => e.TextContent).ToList(), outings[0], outings[1]);
        });

        Assert.Equal("Sortie aujourd'hui", button);
        Assert.Equal(["Sorties : Busy Bees", "Selon cette tablette, à 9 h 00."], texts.Take(2));
        Assert.Equal("Public library, vendredi 4 décembre | Aujourd'hui", library.Title);
        Assert.Equal(["Peuvent y aller (2)", "Toddler 1 (pas ici en ce moment)", "Toddler 3 (pas ici en ce moment)"], library.Goes);
        Assert.Equal(["Restent au centre (5)", "Toddler 2 : la famille a dit non (pas ici en ce moment)"], library.Stays.Take(2));
        Assert.Equal("Toddler 1 : consentement expiré le 3 décembre 2026 (pas ici en ce moment)", playground.Stays[1]);
    }

    /// <summary>
    /// A day with two plans in Busy Bees. The first toddler's is for peanuts: their mother agreed to it, and
    /// the EpiPen expires in 16 days. The third's is for asthma: no parent agreed yet, and Grace read it.
    /// </summary>
    private ClassroomDay WithPlans(ClassroomDay day) => day with
    {
        Plans =
        [
            new ClassroomPlan(
                Guid.NewGuid(), Toddlers[0].Id,
                new IndividualPlanContent(
                    true, false, "Anaphylactic allergy to peanuts", "Hives\nTrouble breathing", "1. EpiPen in the thigh\n2. Call 911",
                    "EpiPen Jr, in the red bag by the door", "Staff, in the red bag", "No nuts in the room", Away: "The red bag comes along"),
                day.Date.AddDays(16), new IndividualPlanAgreed(new(2026, 9, 8), time.GetUtcNow(), "Ana Santos", "Mother", null), []),
            new ClassroomPlan(
                Guid.NewGuid(), Toddlers[2].Id,
                new IndividualPlanContent(false, true, "Asthma", "Wheezing", "Sit them up, and call a parent", Supports: "A rest after running"),
                null, null, [Grace.Id]),
        ],
    };

    private static IEnumerable<string> PartsOfPlan(IRenderedComponent<RoomScreen> screen) =>
        screen.FindAll("[data-testid=plan-panel] dt").Select(d => $"{d.TextContent}: {(d.NextElementSibling!.QuerySelectorAll("li") is { Length: > 0 } people
            ? string.Join("; ", people.Select(p => Squash(p.TextContent, keepSpaces: true)))
            : Squash(d.NextElementSibling.TextContent, keepSpaces: true))}");

    [Fact]
    public void AChildsPlan_OpensBesideTheirName_WithWhatToDoFirst_AndWhomToCall()
    {
        store.Day = WithPlans(store.Day);
        var screen = Render<RoomScreen>();
        // A child who isn't here yet has theirs too, and one without a plan has no button.
        Assert.Equal(["Plan for Toddler 1", "Plan for Toddler 3"], screen.FindAll("[data-testid=plan-button]").Select(b => b.GetAttribute("aria-label")));
        Assert.Empty(screen.FindAll("[data-testid=plan-panel]"));

        screen.Find("button[aria-label='Plan for Toddler 1']").Click();

        Assert.Equal("true", screen.Find("button[aria-label='Plan for Toddler 1']").GetAttribute("aria-expanded"));
        Assert.Equal("Plan for Toddler 1", screen.Find("[data-testid=plan-panel] h4").TextContent);
        Assert.Equal("The medication expires on December 20, 2026: ask the parent for a new one.", screen.Find("[data-testid=plan-panel-expiring]").TextContent);
        // Never the father, who may not pick them up.
        Assert.Equal(
            [
                "Allergy or medical need: Anaphylactic allergy to peanuts", "Signs to watch for: Hives Trouble breathing", "What staff do: 1. EpiPen in the thigh 2. Call 911",
                "Medication: EpiPen Jr, in the red bag by the door It expires on December 20, 2026.", "Who may carry it: Staff, in the red bag",
                "Whom to call: Ana Santos Mother 416-555-0101; Ben Okafor Neighbour No phone number on file",
                "Prevention: No nuts in the room", "In an evacuation or on an outing: The red bag comes along",
            ],
            PartsOfPlan(screen));
        Assert.Equal("Agreed: Ana Santos (Mother), in the app on September 8, 2026.", screen.Find("[data-testid=plan-panel-standing]").TextContent);

        // Another child's takes its place; nothing is on file about whom to call for them.
        screen.Find("button[aria-label='Plan for Toddler 3']").Click();
        Assert.Equal("Plan for Toddler 3", Assert.Single(screen.FindAll("[data-testid=plan-panel] h4")).TextContent);
        Assert.Contains("Whom to call: No contacts are on file for Toddler 3. Tell the director.", PartsOfPlan(screen));
        Assert.Empty(screen.FindAll("[data-testid=plan-panel-expiring], [data-testid=plan-panel-reads]"));
        Assert.Equal("No parent has agreed to it yet.", screen.Find("[data-testid=plan-panel-standing]").TextContent);
        Assert.Equal("✓ Grace Mensah has read this plan.", screen.Find("[data-testid=plan-panel-read]").TextContent);
        Button(screen, "Close").Click();
        Assert.Empty(screen.FindAll("[data-testid=plan-panel]"));
    }

    [Fact]
    public void ThePersonWhoUnlocked_IsAskedToReadThePlans_AndSaysTheyDid()
    {
        store.Day = WithPlans(store.Day);
        var screen = Render<RoomScreen>();
        Assert.Equal(["Grace Mensah hasn't read the plan for:", "Toddler 1"], screen.Find("[data-testid=plans-to-read]").Children.Select(e => e.TextContent));

        // From the list, the screen goes to the plan, also when it was open already.
        screen.Find("button[aria-label='Read the plan for Toddler 1']").Click();
        JSInterop.VerifyFocusAsyncInvoke();
        screen.Find("button[aria-label='Read the plan for Toddler 1']").Click();
        JSInterop.VerifyFocusAsyncInvoke(2);

        screen.Find("[data-testid=plan-panel-reads]").Click();

        screen.WaitForAssertion(() => Assert.Equal("Saved: Grace Mensah has read the plan for Toddler 1.", screen.Find("[data-testid=room-message]").TextContent));
        Assert.Empty(screen.FindAll("[data-testid=plan-panel], [data-testid=plans-to-read]"));
        screen.Find("button[aria-label='Plan for Toddler 1']").Click();
        Assert.Equal("✓ Grace Mensah has read this plan.", screen.Find("[data-testid=plan-panel-read]").TextContent);
        Assert.Empty(screen.FindAll("[data-testid=plan-panel-reads]"));
        JSInterop.VerifyFocusAsyncInvoke(2);
    }

    [Fact]
    public void APlanThatChangedMeanwhile_IsShownAsItIsNow_AndIsStillToRead()
    {
        store.Day = WithPlans(store.Day);
        var screen = Render<RoomScreen>();
        screen.Find("button[aria-label='Plan for Toddler 1']").Click();
        store.NextReading = _ =>
        {
            store.Day = store.Day with
            {
                Plans = [store.Day.Plans![0] with { Id = Guid.NewGuid(), Content = store.Day.Plans[0].Content with { Medication = "Allerject, in the red bag by the door" } }, store.Day.Plans[1]],
            };
            return Task.FromResult(ClassroomSaveResult.Refuse("This plan has changed. Read it as it is now."));
        };

        screen.Find("[data-testid=plan-panel-reads]").Click();

        screen.WaitForAssertion(() => Assert.Equal("This plan has changed. Read it as it is now.", screen.Find("[data-testid=plan-panel-problem]").TextContent));
        Assert.Contains("Medication: Allerject, in the red bag by the door It expires on December 20, 2026.", PartsOfPlan(screen));
        Assert.Single(screen.FindAll("[data-testid=plan-to-read]"));

        store.NextReading = null;
        screen.Find("[data-testid=plan-panel-reads]").Click();
        screen.WaitForAssertion(() => Assert.Empty(screen.FindAll("[data-testid=plan-panel], [data-testid=plan-to-read]")));
    }

    [Fact]
    public void APlan_OpensWithNoConnection_FromTheCopyOnTheDevice_ButSayingItWasReadWaits()
    {
        Services.AddSingleton<IClassroomDeviceCopy>(new MemoryDeviceCopy { Day = WithPlans(store.Day), LoadedAtUtc = time.GetUtcNow().AddMinutes(-18) });
        store.FailLoads = 1;
        store.NextReading = _ => throw new HttpRequestException("no connection");

        var screen = Render<RoomScreen>();
        Assert.Single(screen.FindAll("[data-testid=ratio-offline]"));
        screen.Find("button[aria-label='Plan for Toddler 1']").Click();
        Assert.Contains("What staff do: 1. EpiPen in the thigh 2. Call 911", PartsOfPlan(screen));

        screen.Find("[data-testid=plan-panel-reads]").Click();

        screen.WaitForAssertion(() => Assert.Equal(
            "This wasn't saved: no connection to the server. The plan can be read without one; press the button again when the connection is back.",
            screen.Find("[data-testid=plan-panel-problem]").TextContent));
        Assert.False(screen.Find("[data-testid=plan-panel-reads]").HasAttribute("disabled"));
    }

    [Fact]
    public void WhenNobodyIsKnownToHaveUnlocked_ThePlansOpen_AndAskNobody()
    {
        store.Day = WithPlans(store.Day) with { UnlockedBy = null };
        var screen = Render<RoomScreen>();
        Assert.Empty(screen.FindAll("[data-testid=plans-to-read]"));

        screen.Find("button[aria-label='Plan for Toddler 1']").Click();

        Assert.Single(screen.FindAll("[data-testid=plan-panel]"));
        Assert.Empty(screen.FindAll("[data-testid=plan-panel-reads], [data-testid=plan-panel-read]"));
    }

    [Fact]
    public void AnOuting_SaysWhatGoesAlong_FromThePlansOfTheChildrenWhoGo()
    {
        store.Day = WithPlans(WithOutings(store.Day));
        var screen = Render<RoomScreen>();
        screen.Find("[data-testid=outings-button]").Click();

        // Both go to the library, but the asthma plan says nothing about medication or outings. At the playground neither goes.
        Assert.Equal(
            ["Toddler 1", "EpiPen Jr, in the red bag by the door", "The red bag comes along"],
            Assert.Single(screen.FindAll("[data-testid=outing-plans] li")).Children.Select(e => e.TextContent));
    }

    [Fact]
    public void InFrench_ThePlanReadsInFrench()
    {
        store.Day = WithPlans(WithOutings(store.Day));
        var (texts, parts, outing) = Alaga.Web.Localization.Languages.In("fr", () =>
        {
            var screen = Render<RoomScreen>();
            screen.Find("[data-testid=outings-button]").Click();
            var takes = screen.Find("[data-testid=outing] h5.takes").TextContent;
            screen.Find("[data-testid=plan-button]").Click();
            return (screen.FindAll("[data-testid=plans-to-read] span, [data-testid=plan-button], [data-testid=plan-panel] h4, [data-testid=plan-panel-expiring], [data-testid=plan-panel-standing], [data-testid=plan-panel-reads]").Select(e => e.TextContent).ToList(),
                PartsOfPlan(screen).Select(p => p.Split(": ")[0]).ToList(), takes);
        });

        Assert.Equal(
            [
                "Grace Mensah n'a pas lu le plan de :", "Plan", "Plan pour Toddler 1", "Le médicament expire le 20 décembre 2026 : demandez-en un nouveau au parent ou tuteur.",
                "Accord donné : Ana Santos (Mother), dans l'application le 8 septembre 2026.", "Je suis Grace Mensah et j'ai lu ce plan", "Plan",
            ],
            texts);
        Assert.Equal(
            ["Allergie ou besoin médical", "Signes à surveiller", "Ce que fait le personnel", "Médicament", "Personnes qui peuvent l'avoir sur elles", "Personnes à appeler", "Prévention", "En cas d'évacuation ou de sortie"],
            parts);
        Assert.Equal("À emporter, selon les plans des enfants", outing);
    }

    [Fact]
    public void StartingWithNoConnection_AndOnlyAnEarlierDaysCopy_TheScreenSaysTheEntriesAreKept_AndSendsThemLater()
    {
        // 4:00 PM in Toronto yesterday.
        var checkOut = new ClassroomEntry(Guid.NewGuid(), AttendanceKind.ChildCheckedOut, new DateTimeOffset(2026, 12, 3, 21, 0, 0, TimeSpan.Zero), ChildId: Toddlers[0].Id);
        var copy = new MemoryDeviceCopy
        {
            Day = store.Day with { Date = new DateOnly(2026, 12, 3) },
            LoadedAtUtc = checkOut.OccurredAtUtc,
            Queue = [new(checkOut.OccurredAtUtc, checkOut)],
        };
        Services.AddSingleton<IClassroomDeviceCopy>(copy);
        store.FailLoads = 1;

        var screen = Render<RoomScreen>();

        Assert.Equal(
            "Today's attendance couldn't be loaded. Check the connection, then try again. 1 entry made on this tablet is kept on it and sent when the connection is back.",
            screen.Find("[data-testid=room-load-error] p").TextContent);
        Assert.Empty(store.Saved);

        screen.Find("[data-testid=room-load-error] button").Click();
        screen.WaitForAssertion(() => Assert.Empty(copy.Queue));
        Assert.Equal(checkOut, Assert.Single(store.Saved));
        Assert.Equal(new DateOnly(2026, 12, 4), copy.Day!.Date);
    }

    [Fact]
    public void AnEntryTheServerAlreadyHad_WhenTheAppStopped_IsntSentAgainOrShownAsWaiting()
    {
        var checkIn = new ClassroomEntry(Guid.NewGuid(), AttendanceKind.ChildCheckedIn, time.GetUtcNow().AddMinutes(-1), ChildId: Toddlers[0].Id, RoomId: BusyBees.Id);
        store.Saved.Add(checkIn);
        var copy = new MemoryDeviceCopy { Queue = [new(checkIn.OccurredAtUtc, checkIn)] };
        Services.AddSingleton<IClassroomDeviceCopy>(copy);
        store.Next = _ => throw new InvalidOperationException("Nothing should be sent.");

        var screen = Render<RoomScreen>();

        screen.WaitForAssertion(() => Assert.Empty(copy.Queue));
        Assert.Single(store.Saved);
        Assert.Empty(screen.FindAll("[data-testid=not-saved], [data-testid=saving]"));
        Assert.Equal("1", screen.FindAll("[data-testid=room-count]")[0].TextContent);
    }

    [Fact]
    public void WhenTheDayCantBeLoadedAgain_TheRatioSaysItIsThisTabletsOnly_AndTheScreenTriesEveryFewSeconds()
    {
        // The web tablet, with no copy on the device: the notice comes from a failed load too.
        var screen = Render<RoomScreen>();
        Assert.Empty(screen.FindAll("[data-testid=ratio-offline]"));

        store.FailLoads = 2;
        time.Advance(RoomScreen.ReloadEvery);
        time.Tick();
        screen.WaitForAssertion(() => Assert.Equal(1, store.FailLoads));
        screen.WaitForAssertion(() => Assert.Contains("since 10:00 AM", screen.Find("[data-testid=ratio-offline]").TextContent));

        // Not every second: after RetryAfter.
        time.Advance(TimeSpan.FromSeconds(1));
        time.Tick();
        Assert.Equal(1, store.FailLoads);
        time.Advance(RoomScreen.RetryAfter);
        time.Tick();
        screen.WaitForAssertion(() => Assert.Equal(0, store.FailLoads));
        Assert.Single(screen.FindAll("[data-testid=ratio-offline]"));

        time.Advance(RoomScreen.RetryAfter);
        time.Tick();
        screen.WaitForAssertion(() => Assert.Empty(screen.FindAll("[data-testid=ratio-offline]")));
    }

    private static string Squash(string text, bool keepSpaces = false) =>
        keepSpaces
            ? string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
            : string.Concat(text.Where(c => !char.IsWhiteSpace(c)));

    private sealed class FakeStore : IClassroomStore
    {
        public ClassroomDay Day { get; set; } = null!;

        public List<ClassroomEntry> Saved { get; } = [];

        public List<ReportEntryRecord> SavedReports { get; } = [];

        public List<ClassroomPhotoUpload> SavedPhotos { get; } = [];

        /// <summary>Families' likes and comments on saved photos.</summary>
        public List<(Guid PhotoId, ClassroomPhotoReaction Reaction)> Reactions { get; } = [];

        /// <summary>How the next photo answers; null saves it.</summary>
        public Func<ClassroomPhotoUpload, Task<ClassroomSaveResult>>? NextPhoto { get; set; }

        public Task<ClassroomSaveResult> RemovePhotoAsync(Guid photoId, CancellationToken cancellationToken = default)
        {
            SavedPhotos.RemoveAll(p => p.Id == photoId);
            return Task.FromResult(ClassroomSaveResult.Ok);
        }

        public async Task<ClassroomSaveResult> SavePhotoAsync(ClassroomPhotoUpload photo, CancellationToken cancellationToken = default)
        {
            var result = NextPhoto is null ? ClassroomSaveResult.Ok : await NextPhoto(photo);
            if (result.Saved && SavedPhotos.All(p => p.Id != photo.Id))
            {
                SavedPhotos.Add(photo);
            }
            return result;
        }

        /// <summary>Incident reports sent, each once.</summary>
        public List<IncidentRecord> SavedIncidents { get; } = [];

        /// <summary>How the next incident report answers; null stores it, and the day then shows it.</summary>
        public Func<IncidentRecord, Task<ClassroomSaveResult>>? NextIncident { get; set; }

        public async Task<ClassroomSaveResult> SaveIncidentAsync(IncidentRecord incident, CancellationToken cancellationToken = default)
        {
            var result = NextIncident is null ? ClassroomSaveResult.Ok : await NextIncident(incident);
            if (result.Saved && SavedIncidents.All(i => i.Id != incident.Id))
            {
                SavedIncidents.Add(incident);
                Day = Day with { DayIncidents = [.. Day.Incidents, incident with { RecordedBy = "Grace Mensah" }] };
            }
            return result;
        }

        /// <summary>What staff found out, each once.</summary>
        public List<AttendanceNoticeRecord> SavedNotices { get; } = [];

        /// <summary>How the next one answers; null stores it, and the day then shows it as the server would.</summary>
        public Func<AttendanceNoticeRecord, Task<ClassroomSaveResult>>? NextNotice { get; set; }

        /// <summary>The time the server stores one at.</summary>
        public Func<DateTimeOffset> Now { get; set; } = () => DateTimeOffset.UtcNow;

        public async Task<ClassroomSaveResult> SaveNoticeAsync(AttendanceNoticeRecord notice, CancellationToken cancellationToken = default)
        {
            var result = NextNotice is null ? ClassroomSaveResult.Ok : await NextNotice(notice);
            if (result.Saved && SavedNotices.All(n => n.Id != notice.Id))
            {
                SavedNotices.Add(notice);
                Day = Day with { Notices = [.. Day.Notices ?? [], notice with { RecordedAtUtc = Now(), RecordedBy = "Grace Mensah" }] };
            }
            return result;
        }

        /// <summary>How the next reading of a plan answers; null stores it for the person the screen named.</summary>
        public Func<Guid, Task<ClassroomSaveResult>>? NextReading { get; set; }

        public async Task<ClassroomSaveResult> ReadPlanAsync(Guid planId, Guid staffMemberId, CancellationToken cancellationToken = default)
        {
            var result = NextReading is null ? ClassroomSaveResult.Ok : await NextReading(planId);
            if (result.Saved)
            {
                Day = Day with { Plans = Day.Plans!.Select(p => p.Id == planId ? p with { ReadBy = [.. p.ReadBy, staffMemberId] } : p).ToList() };
            }
            return result;
        }

        /// <summary>Observations sent, each once.</summary>
        public List<ClassroomObservation> SavedObservations { get; } = [];

        /// <summary>How the next observation answers; null stores it.</summary>
        public Func<ClassroomObservation, Task<ClassroomSaveResult>>? NextObservation { get; set; }

        public async Task<ClassroomSaveResult> SaveObservationAsync(ClassroomObservation observation, CancellationToken cancellationToken = default)
        {
            var result = NextObservation is null ? ClassroomSaveResult.Ok : await NextObservation(observation);
            if (result.Saved && SavedObservations.All(o => o.Id != observation.Id))
            {
                SavedObservations.Add(observation);
                if (observation.Photo is { } photo && SavedPhotos.All(p => p.Id != photo.Id))
                {
                    SavedPhotos.Add(photo);
                }
            }
            return result;
        }

        public List<MedicationDoseRecord> SavedDoses { get; } = [];

        public Func<MedicationDoseRecord, Task<ClassroomSaveResult>>? NextDose { get; set; }

        public async Task<ClassroomSaveResult> SaveDoseAsync(MedicationDoseRecord dose, CancellationToken cancellationToken = default)
        {
            var result = NextDose is null ? ClassroomSaveResult.Ok : await NextDose(dose);
            if (result.Saved && SavedDoses.All(d => d.Id != dose.Id))
            {
                SavedDoses.Add(dose);
                Day = Day with { DayDoses = [.. Day.Doses, dose with { RecordedBy = "Grace Mensah" }] };
            }
            return result;
        }

        /// <summary>Each child's conversation with their family, oldest first.</summary>
        public Dictionary<Guid, List<ConversationMessage>> Messages { get; } = [];

        /// <summary>How the next reply answers; null sends it.</summary>
        public Func<string, Task<ClassroomSaveResult>>? NextMessage { get; set; }

        /// <summary>How many times a conversation was opened, so the read mark can be seen.</summary>
        public List<Guid> Opened { get; } = [];

        public Task<IReadOnlyList<ConversationMessage>> LoadMessagesAsync(Guid childId, CancellationToken cancellationToken = default)
        {
            Opened.Add(childId);
            // Opening marks the family's messages read, as the server does.
            if (Day.UnreadMessages.ContainsKey(childId))
            {
                Day = Day with { Unread = Day.UnreadMessages.Where(u => u.Key != childId).ToDictionary() };
            }
            return Task.FromResult<IReadOnlyList<ConversationMessage>>([.. Messages.GetValueOrDefault(childId) ?? []]);
        }

        public async Task<ClassroomSaveResult> SendMessageAsync(Guid childId, string text, CancellationToken cancellationToken = default)
        {
            var result = NextMessage is null ? ClassroomSaveResult.Ok : await NextMessage(text);
            if (result.Saved)
            {
                if (!Messages.TryGetValue(childId, out var list))
                {
                    Messages[childId] = list = [];
                }
                list.Add(new ConversationMessage(Guid.NewGuid(), DateTimeOffset.UtcNow, false, "Grace Mensah", text));
            }
            return result;
        }

        /// <summary>How the next report entries answer; null saves at once.</summary>
        public Func<ReportEntryRecord, Task<ClassroomSaveResult>>? NextReport { get; set; }

        /// <summary>How the next saves answer; null saves at once.</summary>
        public Func<ClassroomEntry, Task<ClassroomSaveResult>>? Next { get; set; }

        public int FailLoads { get; set; }

        public List<Func<Task>> Watchers { get; } = [];

        /// <summary>Entries another tablet saved, which this screen hasn't seen.</summary>
        public List<ClassroomEntry> SavedElsewhere { get; } = [];

        /// <summary>What was recorded before, as the server has it: a parent's own check-in says who it was.</summary>
        public List<AttendanceRecord> AtTheDoor { get; } = [];

        public IDisposable WatchChanges(Func<Task> onChanged)
        {
            Watchers.Add(onChanged);
            return new Unwatch(() => Watchers.Remove(onChanged));
        }

        /// <summary>Another device saved an entry: tell the screens watching.</summary>
        public async Task ChangedElsewhereAsync(ClassroomEntry entry)
        {
            SavedElsewhere.Add(entry);
            foreach (var watcher in Watchers.ToList())
            {
                await watcher();
            }
        }

        private sealed class Unwatch(Action action) : IDisposable
        {
            public void Dispose() => action();
        }

        /// <summary>What loading the day waits for; null answers at once.</summary>
        public Func<Task>? BeforeLoad { get; set; }

        public async Task<ClassroomDay> LoadDayAsync(CancellationToken cancellationToken = default)
        {
            if (FailLoads > 0)
            {
                FailLoads--;
                throw new HttpRequestException("No connection");
            }
            if (BeforeLoad is not null)
            {
                await BeforeLoad();
            }
            // Received in the order sent, as the server would stamp them.
            return Day with
            {
                Events = [.. AtTheDoor, .. Saved.Concat(SavedElsewhere).Select((e, i) => e.ToRecord(e.OccurredAtUtc.AddTicks(i)))],
                Reports = [.. SavedReports.Select((e, i) => e with { ReceivedAtUtc = e.OccurredAtUtc.AddTicks(i) })],
                DayPhotos = [.. SavedPhotos.Select(p => new ClassroomPhoto(p.Id, p.TakenAtUtc, p.Caption, p.ChildIds, $"app/photos/{p.Id:N}",
                    Reactions.Where(r => r.PhotoId == p.Id).Select(r => r.Reaction).ToList()))],
            };
        }

        public async Task<ClassroomSaveResult> SaveReportAsync(ReportEntryRecord entry, CancellationToken cancellationToken = default)
        {
            var result = NextReport is null ? ClassroomSaveResult.Ok : await NextReport(entry);
            if (result.Saved && SavedReports.All(e => e.Id != entry.Id))
            {
                SavedReports.Add(entry);
            }
            return result;
        }

        public async Task<ClassroomSaveResult> SaveAsync(ClassroomEntry entry, CancellationToken cancellationToken = default)
        {
            var result = Next is null ? ClassroomSaveResult.Ok : await Next(entry);
            if (result.Saved && Saved.All(e => e.Id != entry.Id))
            {
                Saved.Add(entry);
            }
            return result;
        }
    }

    /// <summary>A clock the test moves, whose timers fire only when the test says.</summary>
    private sealed class ManualTime(DateTimeOffset start) : TimeProvider
    {
        private readonly List<(TimerCallback Callback, object? State)> timers = [];
        private DateTimeOffset now = start;

        public override DateTimeOffset GetUtcNow() => now;

        public void Advance(TimeSpan by) => now += by;

        public void Tick()
        {
            foreach (var (callback, state) in timers.ToList())
            {
                callback(state);
            }
        }

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            timers.Add((callback, state));
            return new NoTimer();
        }

        private sealed class NoTimer : ITimer
        {
            public bool Change(TimeSpan dueTime, TimeSpan period) => true;

            public void Dispose()
            {
            }

            public ValueTask DisposeAsync() => ValueTask.CompletedTask;
        }
    }
}
