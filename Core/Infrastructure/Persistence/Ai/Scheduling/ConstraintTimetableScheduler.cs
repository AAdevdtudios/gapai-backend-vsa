using System.Globalization;

namespace Core.Infrastructure.Persistence.Ai.Scheduling;

public sealed class ConstraintTimetableScheduler
{
  private static readonly TimeSpan DefaultDayStart = new(8, 0, 0);
  private static readonly TimeSpan DefaultDayEnd = new(22, 0, 0);

  public bool TryBuild(
    GenerateTimetableRequest request,
    out IReadOnlyList<ScheduleDay> schedule,
    out TimetableValidationReport report,
    out string failureReason)
  {
    schedule = Array.Empty<ScheduleDay>();
    report = new TimetableValidationReport(false, 0, 1, 100m, 0);
    failureReason = "Invalid request";

    if (!TryParseDate(request.StartDate, out var startDate) ||
        !TryParseDate(request.EndDate, out var endDate) ||
        endDate < startDate ||
        request.StudyHoursPerDay <= 0 ||
        request.Subjects.Count == 0)
    {
      return false;
    }

    var dailyStudyMinutes = request.StudyHoursPerDay * 60;
    var unavailableByDay = BuildUnavailableByDay(request.UnavailableSlots);
    var deadlines = ParseDeadlines(request.Deadlines);

    var builtDays = new List<ScheduleDay>();
    var totalRepairs = 0;

    for (var date = startDate.Date; date <= endDate.Date; date = date.AddDays(1))
    {
      var day = ToShortDay(date.DayOfWeek);
      var windows = BuildAvailableWindows(day, unavailableByDay);
      if (GetTotalMinutes(windows) < dailyStudyMinutes)
      {
        failureReason = $"Insufficient available time on {date:yyyy-MM-dd}";
        return false;
      }

      var weights = BuildDailySubjectWeights(request.Subjects, deadlines, date);

      var built = TryBuildDay(
        date,
        day,
        windows,
        weights,
        dailyStudyMinutes,
        request.BreakMinutes,
        request.StudyStyle,
        out var daySchedule,
        out var repairs);

      totalRepairs += repairs;

      if (!built || daySchedule is null)
      {
        failureReason = $"Failed to satisfy constraints on {date:yyyy-MM-dd}";
        return false;
      }

      builtDays.Add(daySchedule);
    }

    var isValid = ValidateGlobalSchedule(builtDays, request.StudyHoursPerDay, unavailableByDay, startDate, endDate, out var failedRules);
    var deviation = ComputeAllocationDeviation(builtDays, request.Subjects, deadlines, startDate);

    report = new TimetableValidationReport(
      isValid,
      builtDays.Count,
      failedRules,
      deviation,
      totalRepairs);

    if (!isValid)
    {
      failureReason = "Global schedule validation failed";
      return false;
    }

    schedule = builtDays;
    failureReason = string.Empty;
    return true;
  }

  private static bool TryBuildDay(
    DateTime date,
    string day,
    IReadOnlyList<(TimeSpan Start, TimeSpan End)> windows,
    IReadOnlyDictionary<string, decimal> weights,
    int dailyStudyMinutes,
    int breakMinutes,
    string studyStyle,
    out ScheduleDay? daySchedule,
    out int repairs)
  {
    daySchedule = null;
    repairs = 0;

    var studyBlockMinutes = ResolveStudyBlockMinutes(studyStyle, date);
    var normalizedBreak = breakMinutes <= 0 ? 15 : breakMinutes;

    for (var attempt = 0; attempt < 3; attempt++)
    {
      var blocks = BuildDayBlocks(
        date,
        windows,
        weights,
        dailyStudyMinutes,
        normalizedBreak,
        studyBlockMinutes,
        studyStyle,
        attempt);

      if (ValidateDayBlocks(blocks, windows, dailyStudyMinutes))
      {
        daySchedule = new ScheduleDay(
          date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
          day,
          blocks);
        return true;
      }

      repairs++;
    }

    return false;
  }

  private static Dictionary<string, List<(TimeSpan Start, TimeSpan End)>> BuildUnavailableByDay(IReadOnlyList<UnavailableSlot> slots)
  {
    var result = new Dictionary<string, List<(TimeSpan Start, TimeSpan End)>>(StringComparer.OrdinalIgnoreCase);

    foreach (var slot in slots)
    {
      if (!TryParseTime(slot.Start, out var start) || !TryParseTime(slot.End, out var end) || end <= start)
        continue;

      var day = NormalizeDay(slot.Day);
      if (day is null)
        continue;

      if (!result.TryGetValue(day, out var daySlots))
      {
        daySlots = new List<(TimeSpan Start, TimeSpan End)>();
        result[day] = daySlots;
      }

      daySlots.Add((start, end));
    }

    foreach (var key in result.Keys.ToList())
      result[key] = result[key].OrderBy(x => x.Start).ToList();

    return result;
  }

  private static List<(string Subject, DateTime Date)> ParseDeadlines(IReadOnlyList<DeadlineInfo> deadlines)
  {
    var parsed = new List<(string Subject, DateTime Date)>();

    foreach (var deadline in deadlines)
    {
      if (string.IsNullOrWhiteSpace(deadline.Subject) || !TryParseDate(deadline.Date, out var date))
        continue;

      parsed.Add((deadline.Subject.Trim(), date.Date));
    }

    return parsed;
  }

  private static IReadOnlyDictionary<string, decimal> BuildDailySubjectWeights(
    IReadOnlyList<SubjectInfo> subjects,
    IReadOnlyList<(string Subject, DateTime Date)> deadlines,
    DateTime currentDate)
  {
    var weights = new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase);

    foreach (var subject in subjects)
    {
      var name = subject.Name.Trim();
      if (string.IsNullOrWhiteSpace(name))
        continue;

      var priority = subject.Priority.Trim().ToLowerInvariant() switch
      {
        "high" => 3m,
        "medium" => 2m,
        "low" => 1m,
        _ => 1m
      };

      var nearestDays = deadlines
        .Where(d => d.Subject.Equals(name, StringComparison.OrdinalIgnoreCase))
        .Select(d => (d.Date - currentDate.Date).Days)
        .Where(x => x >= 0)
        .DefaultIfEmpty(999)
        .Min();

      // Strong urgency curve: grows sharply near deadline.
      var urgency = nearestDays >= 999 ? 1m : 1m + (6m / (nearestDays + 1));

      // Day-before-deadline boost for review dominance.
      if (nearestDays == 1)
        urgency *= 1.8m;

      weights[name] = priority * urgency;
    }

    if (weights.Count == 0)
      weights["General"] = 1m;

    return weights;
  }

  private static List<(TimeSpan Start, TimeSpan End)> BuildAvailableWindows(
    string day,
    IReadOnlyDictionary<string, List<(TimeSpan Start, TimeSpan End)>> unavailableByDay)
  {
    var blocked = unavailableByDay.TryGetValue(day, out var raw)
      ? raw
      : new List<(TimeSpan Start, TimeSpan End)>();

    var windows = new List<(TimeSpan Start, TimeSpan End)>();
    var cursor = DefaultDayStart;

    foreach (var block in blocked)
    {
      if (block.Start > cursor)
        windows.Add((cursor, Min(block.Start, DefaultDayEnd)));

      if (block.End > cursor)
        cursor = block.End;

      if (cursor >= DefaultDayEnd)
        break;
    }

    if (cursor < DefaultDayEnd)
      windows.Add((cursor, DefaultDayEnd));

    return windows.Where(w => w.End > w.Start).ToList();
  }

  private static List<StudyBlock> BuildDayBlocks(
    DateTime date,
    IReadOnlyList<(TimeSpan Start, TimeSpan End)> windows,
    IReadOnlyDictionary<string, decimal> subjectWeights,
    int totalStudyMinutes,
    int breakMinutes,
    int studyBlockMinutes,
    string studyStyle,
    int attempt)
  {
    var subjectMinutes = AllocateSubjectMinutes(totalStudyMinutes, subjectWeights);
    var orderedSubjects = OrderSubjectsForDay(subjectWeights, date, attempt);

    var blocks = new List<StudyBlock>();
    var remainingStudy = totalStudyMinutes;
    var windowIndex = 0;
    var cursor = ResolveStartCursor(windows, date, studyStyle, attempt);
    string? lastSubject = null;
    var slotIndex = 0;
    var cycle = ResolveBreakCycle(studyStyle, date, attempt);
    var studyBlocksSinceBreak = 0;

    while (remainingStudy > 0 && windowIndex < windows.Count)
    {
      var window = windows[windowIndex];
      if (cursor < window.Start)
        cursor = window.Start;

      if (cursor >= window.End)
      {
        windowIndex++;
        if (windowIndex < windows.Count)
          cursor = windows[windowIndex].Start;
        continue;
      }

      var subject = PickNextSubject(orderedSubjects, subjectMinutes, lastSubject, slotIndex);
      var requestedStudy = Math.Min(studyBlockMinutes, remainingStudy);
      var available = (int)(window.End - cursor).TotalMinutes;
      var studyMinutes = Math.Min(requestedStudy, available);

      if (studyMinutes <= 0)
      {
        windowIndex++;
        continue;
      }

      var s = cursor;
      var e = cursor.Add(TimeSpan.FromMinutes(studyMinutes));
      blocks.Add(new StudyBlock(subject, ToTime(s), ToTime(e), "study"));
      subjectMinutes[subject] = Math.Max(0, subjectMinutes[subject] - studyMinutes);
      remainingStudy -= studyMinutes;
      cursor = e;
      lastSubject = subject;
      slotIndex++;
      studyBlocksSinceBreak++;

      if (remainingStudy <= 0 || breakMinutes <= 0)
        continue;

      var shouldBreak = studyBlocksSinceBreak >= cycle;
      if (!shouldBreak)
        continue;

      var breakAvailable = (int)(window.End - cursor).TotalMinutes;
      var actualBreak = Math.Min(breakMinutes, breakAvailable);
      if (actualBreak > 0)
      {
        var bs = cursor;
        var be = cursor.Add(TimeSpan.FromMinutes(actualBreak));
        blocks.Add(new StudyBlock(null, ToTime(bs), ToTime(be), "break"));
        cursor = be;
        studyBlocksSinceBreak = 0;
      }
    }

    return blocks;
  }

  private static Dictionary<string, int> AllocateSubjectMinutes(int totalMinutes, IReadOnlyDictionary<string, decimal> weights)
  {
    var minutes = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
    var totalWeight = weights.Values.Sum();

    var assigned = 0;
    foreach (var subject in weights.Keys)
    {
      var m = (int)Math.Floor((decimal)totalMinutes * (weights[subject] / totalWeight));
      minutes[subject] = m;
      assigned += m;
    }

    var remaining = totalMinutes - assigned;
    foreach (var subject in weights.Keys.OrderByDescending(x => weights[x]))
    {
      if (remaining <= 0)
        break;
      minutes[subject] += 1;
      remaining--;
    }

    return minutes;
  }

  private static string PickNextSubject(
    IReadOnlyList<string> orderedSubjects,
    IReadOnlyDictionary<string, int> remainingMinutes,
    string? lastSubject,
    int slotIndex)
  {
    var rotated = Rotate(orderedSubjects, slotIndex % Math.Max(1, orderedSubjects.Count));

    foreach (var subject in rotated)
    {
      if (!remainingMinutes.TryGetValue(subject, out var minutes) || minutes <= 0)
        continue;

      if (!string.Equals(subject, lastSubject, StringComparison.OrdinalIgnoreCase))
        return subject;
    }

    foreach (var subject in rotated)
      if (remainingMinutes.TryGetValue(subject, out var minutes) && minutes > 0)
        return subject;

    return orderedSubjects.First();
  }

  private static IReadOnlyList<string> OrderSubjectsForDay(
    IReadOnlyDictionary<string, decimal> subjectWeights,
    DateTime date,
    int attempt)
  {
    var baseOrder = subjectWeights
      .OrderByDescending(x => x.Value)
      .ThenBy(x => x.Key, StringComparer.OrdinalIgnoreCase)
      .Select(x => x.Key)
      .ToList();

    if (baseOrder.Count <= 1)
      return baseOrder;

    var rotation = (date.DayOfYear + attempt) % baseOrder.Count;
    return Rotate(baseOrder, rotation);
  }

  private static List<string> Rotate(IReadOnlyList<string> values, int rotation)
  {
    if (values.Count == 0)
      return [];

    rotation %= values.Count;
    if (rotation == 0)
      return values.ToList();

    return values.Skip(rotation).Concat(values.Take(rotation)).ToList();
  }

  private static int ResolveStudyBlockMinutes(string studyStyle, DateTime date)
  {
    var normalizedStyle = studyStyle.Trim().ToLowerInvariant();
    var cycle = normalizedStyle switch
    {
      StudyStyles.Distributed => new[] { 40, 45, 50 },
      StudyStyles.Cram => new[] { 55, 60, 50 },
      _ => new[] { 45, 50, 55 }
    };

    return cycle[date.DayOfYear % cycle.Length];
  }

  private static TimeSpan ResolveStartCursor(
    IReadOnlyList<(TimeSpan Start, TimeSpan End)> windows,
    DateTime date,
    string studyStyle,
    int attempt)
  {
    var baseAnchor = studyStyle.Trim().ToLowerInvariant() switch
    {
      StudyStyles.Distributed => new TimeSpan(9, 0, 0),
      StudyStyles.Cram => new TimeSpan(10, 0, 0),
      _ => new TimeSpan(8, 30, 0)
    };

    var variationSteps = new[] { 0, 20, 35, 50, 65, 80 };
    var variation = variationSteps[(date.DayOfYear + attempt) % variationSteps.Length];
    var target = baseAnchor.Add(TimeSpan.FromMinutes(variation));

    foreach (var window in windows)
    {
      if (target >= window.Start && target < window.End)
        return target;

      if (target < window.Start)
        return window.Start;
    }

    return windows[0].Start;
  }

  private static int ResolveBreakCycle(string studyStyle, DateTime date, int attempt)
  {
    var normalizedStyle = studyStyle.Trim().ToLowerInvariant();
    var cycle = normalizedStyle switch
    {
      StudyStyles.Distributed => new[] { 2, 3, 2, 3 },
      StudyStyles.Cram => new[] { 3, 3, 2, 3 },
      _ => new[] { 2, 2, 3, 2 }
    };

    return cycle[(date.DayOfYear + attempt) % cycle.Length];
  }

  private static bool ValidateDayBlocks(IReadOnlyList<StudyBlock> blocks, IReadOnlyList<(TimeSpan Start, TimeSpan End)> windows, int requiredStudyMinutes)
  {
    var study = 0;

    for (var i = 0; i < blocks.Count; i++)
    {
      var block = blocks[i];
      if (!TryParseTime(block.Start, out var start) || !TryParseTime(block.End, out var end) || end <= start)
        return false;

      if (i > 0)
      {
        var prev = blocks[i - 1];
        if (!TryParseTime(prev.End, out var prevEnd) || start < prevEnd)
          return false;
      }

      var insideWindow = windows.Any(w => start >= w.Start && end <= w.End);
      if (!insideWindow)
        return false;

      if (block.Type == "study")
      {
        if (string.IsNullOrWhiteSpace(block.Subject))
          return false;

        study += (int)(end - start).TotalMinutes;
      }
      else if (block.Type != "break")
      {
        return false;
      }
    }

    return study == requiredStudyMinutes;
  }

  private static bool ValidateGlobalSchedule(
    IReadOnlyList<ScheduleDay> schedule,
    int studyHoursPerDay,
    IReadOnlyDictionary<string, List<(TimeSpan Start, TimeSpan End)>> unavailableByDay,
    DateTime startDate,
    DateTime endDate,
    out int failedRules)
  {
    failedRules = 0;

    if (schedule.Count != (endDate.Date - startDate.Date).Days + 1)
    {
      failedRules++;
      return false;
    }

    foreach (var day in schedule)
    {
      if (!DateTime.TryParseExact(day.Date, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
      {
        failedRules++;
        continue;
      }

      if (!day.Day.Equals(ToShortDay(date.DayOfWeek), StringComparison.OrdinalIgnoreCase))
      {
        failedRules++;
      }

      var blocked = unavailableByDay.TryGetValue(day.Day, out var slots)
        ? slots
        : new List<(TimeSpan Start, TimeSpan End)>();

      var studyMinutes = 0;
      TimeSpan? previousEnd = null;

      foreach (var block in day.Blocks)
      {
        if (!TryParseTime(block.Start, out var start) || !TryParseTime(block.End, out var end) || end <= start)
        {
          failedRules++;
          continue;
        }

        if (previousEnd.HasValue && start < previousEnd.Value)
          failedRules++;

        if (blocked.Any(slot => start < slot.End && end > slot.Start))
          failedRules++;

        if (block.Type == "study")
        {
          if (string.IsNullOrWhiteSpace(block.Subject))
            failedRules++;
          studyMinutes += (int)(end - start).TotalMinutes;
        }

        previousEnd = end;
      }

      if (studyMinutes != studyHoursPerDay * 60)
        failedRules++;
    }

    return failedRules == 0;
  }

  private static decimal ComputeAllocationDeviation(
    IReadOnlyList<ScheduleDay> schedule,
    IReadOnlyList<SubjectInfo> subjects,
    IReadOnlyList<(string Subject, DateTime Date)> deadlines,
    DateTime startDate)
  {
    var totalActual = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
    foreach (var day in schedule)
    {
      foreach (var block in day.Blocks.Where(b => b.Type == "study" && !string.IsNullOrWhiteSpace(b.Subject)))
      {
        if (!TryParseTime(block.Start, out var s) || !TryParseTime(block.End, out var e))
          continue;

        totalActual[block.Subject!] = totalActual.GetValueOrDefault(block.Subject!, 0) + (int)(e - s).TotalMinutes;
      }
    }

    var expectedWeights = BuildDailySubjectWeights(subjects, deadlines, startDate);
    var totalWeight = expectedWeights.Values.Sum();
    if (totalWeight <= 0 || totalActual.Count == 0)
      return 0m;

    var totalActualMinutes = totalActual.Values.Sum();
    decimal deviation = 0m;

    foreach (var subject in expectedWeights.Keys)
    {
      var expectedPct = expectedWeights[subject] / totalWeight;
      var actualPct = totalActual.TryGetValue(subject, out var mins)
        ? (decimal)mins / totalActualMinutes
        : 0m;

      deviation += Math.Abs(expectedPct - actualPct);
    }

    return Math.Round(deviation * 100m, 2);
  }

  private static bool TryParseTime(string value, out TimeSpan time)
    => TimeSpan.TryParseExact(value, "hh\\:mm", CultureInfo.InvariantCulture, out time);

  private static bool TryParseDate(string value, out DateTime date)
  {
    var formats = new[] { "yyyy-MM-dd", "dd/MM/yyyy" };
    return DateTime.TryParseExact(value, formats, CultureInfo.InvariantCulture, DateTimeStyles.None, out date);
  }

  private static string ToTime(TimeSpan time)
    => time.ToString("hh\\:mm", CultureInfo.InvariantCulture);

  private static string ToShortDay(DayOfWeek day)
    => day switch
    {
      DayOfWeek.Monday => "Mon",
      DayOfWeek.Tuesday => "Tue",
      DayOfWeek.Wednesday => "Wed",
      DayOfWeek.Thursday => "Thu",
      DayOfWeek.Friday => "Fri",
      DayOfWeek.Saturday => "Sat",
      _ => "Sun"
    };

  private static string? NormalizeDay(string value)
  {
    var normalized = value.Trim().ToLowerInvariant();
    return normalized switch
    {
      "mon" or "monday" => "Mon",
      "tue" or "tuesday" => "Tue",
      "wed" or "wednesday" => "Wed",
      "thu" or "thursday" => "Thu",
      "fri" or "friday" => "Fri",
      "sat" or "saturday" => "Sat",
      "sun" or "sunday" => "Sun",
      _ => null
    };
  }

  private static TimeSpan Min(TimeSpan a, TimeSpan b) => a <= b ? a : b;

  private static int GetTotalMinutes(IReadOnlyList<(TimeSpan Start, TimeSpan End)> windows)
    => windows.Sum(w => (int)(w.End - w.Start).TotalMinutes);
}
