"""A09-01 分组验证。每个入口只写独立临时目录，失败退出非零。"""
import argparse
from collections import Counter
from datetime import datetime, timezone
import json
import os
from pathlib import Path
import platform
import re
import shutil
import subprocess
import sys
import tempfile
import xml.etree.ElementTree as ET

ROOT = Path(__file__).resolve().parents[1]
GAME = ROOT / "game"
CHECKER = ROOT / "tools/contract-check/check.py"
FIXTURE = "Save.Tests.SaveSystemTests"
# 清单独立于本次生成的 XML，防止删测后基数自动缩小。
ORIGINAL = (
    "HasSave_WithoutNewGame_IsFalse",
    "NewGame_CreatesPersistentSave",
    "NewGame_GeneratesExpectedInitialState",
    "Save_Then_Load_RestoresAllFields",
    "SeedData_Category_Distribution_Is_8_8_4",
    "SeedData_Counts_AreCorrect",
    "SeedData_Is_Idempotent",
)
REQUIRED = ORIGINAL + (
    "ConflictAndLegacy_DoNotPickOrModifyEitherFile",
    "LegacyMemoryAndMigration_RollBackThenUpgradeOnce",
    "Memory_ReopensTwiceWithExactFactsAndCrewMetadata",
    "MissingEmptyCorruptAndFuture_AreDistinct",
    "RecoveryCopy_IncludesCommittedWalAndCanBeReopened",
    "Save_FaultDoesNotPublishPartialChanges",
    "Save_RejectsStaleConfirmationAndBrokenReferences",
    'NewGame_FaultRestoresPreviousSnapshot("BEFORE INSERT ON players")',
    'NewGame_FaultRestoresPreviousSnapshot("AFTER INSERT ON ships")',
    'NewGame_FaultRestoresPreviousSnapshot("BEFORE INSERT ON crew_agents")',
    'Memory_RejectsUnknownOrForeignSnapshotWithoutReset("version","99")',
    'Memory_RejectsUnknownOrForeignSnapshotWithoutReset("crew_id","\'other\'")',
    "SaveJson_RejectsAmbiguousOrDeepInput",
    'InvalidPayload_BlocksPreviewLoadAndReplacement("UPDATE players SET money=4294967796")',
    'InvalidPayload_BlocksPreviewLoadAndReplacement("UPDATE players SET inventory_json=\'[]\'")',
    'InvalidPayload_BlocksPreviewLoadAndReplacement("UPDATE ships SET cargo_json=\'null\'")',
    'InvalidPayload_BlocksPreviewLoadAndReplacement("UPDATE crew_agents SET stats_json=\'{}\'")',
    'InvalidPayload_BlocksPreviewLoadAndReplacement("UPDATE crew_agents SET stats_json=json_set(stats_json,\'$.affinity\',999)")',
    'InvalidPayload_BlocksPreviewLoadAndReplacement("UPDATE crew_agents SET stats_json=json_set(stats_json,\'$.skills.Trading\',9999999999)")',
    'InvalidPayload_BlocksPreviewLoadAndReplacement("UPDATE crew_agents SET memory_json=\'{}\'")',
    'InvalidPayload_BlocksPreviewLoadAndReplacement("UPDATE crew_agents SET memory_json=json_set(memory_json,\'$.extra\',\'unknown\')")',
    'InvalidPayload_BlocksPreviewLoadAndReplacement("UPDATE crew_agents SET traits_json=\'[\\"unknown\\"]\'")',
    'InvalidPayload_BlocksPreviewLoadAndReplacement("UPDATE crew_agents SET role=\'bogus\'")',
    'InvalidPayload_BlocksPreviewLoadAndReplacement("DROP TABLE trait_defs")',
    'InvalidPayload_BlocksPreviewLoadAndReplacement("CREATE TABLE other_game (now TEXT)")',
    'SchemaOnlyUpgrade_PreservesMemory(True)',
    'SchemaOnlyUpgrade_PreservesMemory(False)',
)


NAVIGATION = "Navigation.Tests.NavigationTests"
NAVIGATION_REQUIRED = (
    "Weather_PauseAndRestorePreserveState",
    "Weather_SeedAndClockRepeatAcrossDays",
    "Weather_TransitionsAreBoundedAndCrossNorth",
    "Weather_InvalidTimeIsRejected",
    "Sea_FlatReferenceAndLocalConditions",
    "Sea_WavesIgnoreRenderCadenceAndRestoreExactly",
    "Sea_NormalAndVelocityMatchFiniteDifferences",
    "Sea_InvalidSamplesReturnSafeFallback",
)


VESSEL = "Navigation.Tests.VesselTests"
VESSEL_REQUIRED = (
    "Vessel_FlatCalmAndAnchorStayStill",
    "Vessel_DownwindBeatsHeadwindAndCoastsToRest",
    "Vessel_BeamReachRespondsToTrimAndReefing",
    "Vessel_RudderTurnsWithWayAndNoSpinAtRest",
    "Vessel_CargoAndShoalsRespectDraft",
    "Vessel_DockBoundaryStopsBeforeMoving",
    "Vessel_CommandsCheckOwnerAndArguments",
    "Vessel_ReplayAndBadInputsStayBounded",
    "Vessel_SnapshotRestoresMidTurnExactly",
    "Vessel_SnapshotRejectsInvalidFields",
    "Vessel_OarsAllowLowSpeedReverseAndPivot",
    "Vessel_OarsCannotStackOrBypassShore",
)

VOYAGE = "Save.Tests.VoyageSaveTests"
VOYAGE_REQUIRED = (
    'Voyage_RoundTripKeepsModeClockAndPose("shore")',
    'Voyage_RoundTripKeepsModeClockAndPose("deck")',
    'Voyage_RoundTripKeepsModeClockAndPose("helm")',
    "Voyage_MissingKeyAndNewGameClearPose",
    "Voyage_FailedCommitDoesNotPublishCandidate",
    'Voyage_InvalidPayloadPreservesCommittedState("version","999")',
    'Voyage_InvalidPayloadPreservesCommittedState("tick","1.5")',
    'Voyage_InvalidPayloadPreservesCommittedState("tick","17")',
    """Voyage_InvalidPayloadPreservesCommittedState("mode","'bad'")""",
    'Voyage_InvalidPayloadPreservesCommittedState("boat","null")',
    "Voyage_RejectsInconsistentOrNonFinitePose",
)

CREW = "Save.Tests.CrewTests"
CREW_REQUIRED = (
    "Crew_ReadOnlyIdentityAndTraits",
    "Crew_AffinityIsValidatedAgainAndClamped",
    "Crew_OrdersRequireRoleAndAuthority",
    "Crew_ExhaustionBlocksDutyButAllowsRelief",
    "Crew_TraitsModifyChecksWithoutStackingOnLoad",
    "Crew_DangerAndInjuryAreDistinct",
    "Crew_RetiredOrReplacedConversationCannotCommit",
    "Crew_ContextKeepsRecentPledgesPrivatePerMember",
)

ORDERS = "Navigation.Tests.CrewOrdersTests"
ORDERS_REQUIRED = (
    "CrewOrders_DeckIsIndependentOfHelm",
    "CrewOrders_OnlyDelegatedHelmMaySteer",
    "CrewOrders_CommandsGuardArgumentsAndReplay",
    "CrewOrders_RejectUnauthorizedOrExhausted",
    "CrewOrders_RestoreDoesNotGrantAuthority",
)

MARKET = "Economy.Tests.MarketTests"
MARKET_REQUIRED = (
    "Market_QuotesAndCatalogueAreImmutable",
    "Market_AllStockLevelsMatchIndependentRounding",
    "Market_BothSidesConserveMoneyAndPackages",
    "Market_RejectsInvalidAndUnreachableRequests",
    "Market_RejectsInvalidPolicyStockAndCargo",
    "Market_AvailabilityAndBothWalletsAreRequired",
    "Market_CapacityAndWeightUseTheWholeHold",
    "Market_ExpiryClockAndDayCursor",
    "Market_ChangedTermsRequireFreshOffer",
    "Market_RepairsRespectPortCostAndDamage",
    "Market_OrderIdentityIsStructuralAndSurvivesExpiry",
    "Market_TwoCallersCannotOversellOrDoubleCharge",
    "Market_OverflowDoesNotPublish",
    "Market_CandidateAndStorageFailureAreSideEffectFree",
)

# 以已复核的 NUnit 实例全名为准。SQL 内嵌引号和参数顺序也是用例身份的一部分。
MARKET_SAVE = "Save.Tests.MarketSaveTests"
MARKET_SAVE_REQUIRED = (
    'MarketSave_AbortedWriteNeverPublishes("trade_receipts")',
    'MarketSave_AbortedWriteNeverPublishes("players")',
    'MarketSave_AbortedWriteNeverPublishes("ships")',
    'MarketSave_AbortedWriteNeverPublishes("crew_agents")',
    'MarketSave_AbortedWriteNeverPublishes("save_revision")',
    'MarketSave_ClockChangeDuringAuthorizationCannotPublish',
    'MarketSave_ClockRolloverReplaysSupplyOnce',
    'MarketSave_CommitPreservesTwoCrewAndPhysicalState',
    'MarketSave_ConfirmedNewGameClearsOnlyTheOldWorld',
    'MarketSave_DamagedJournalIsReadOnly("UPDATE trade_receipts SET delta=0")',
    'MarketSave_DamagedJournalIsReadOnly("UPDATE trade_receipts SET tax=0")',
    'MarketSave_DamagedJournalIsReadOnly("UPDATE trade_receipts SET gross=999")',
    'MarketSave_DamagedJournalIsReadOnly("UPDATE trade_receipts SET issued=99999")',
    'MarketSave_DamagedJournalIsReadOnly("UPDATE trade_receipts SET item_id=\'other\'")',
    'MarketSave_DamagedJournalIsReadOnly("UPDATE trade_receipts SET order_id=\'bad token\'")',
    'MarketSave_DamagedJournalIsReadOnly("UPDATE trade_receipts SET ship_id=\'somebody\'")',
    'MarketSave_DamagedJournalIsReadOnly("UPDATE trade_receipts SET revision=999")',
    'MarketSave_DamagedJournalIsReadOnly("DELETE FROM trade_receipts")',
    'MarketSave_DamagedJournalIsReadOnly("UPDATE market_state SET receipt_count=77")',
    'MarketSave_DamagedJournalIsReadOnly("UPDATE market_state SET town_json=json_set(town_json,\'$.stock.sugar\',97)")',
    'MarketSave_DamagedJournalIsReadOnly("UPDATE market_state SET market_day=9")',
    'MarketSave_DamagedJournalIsReadOnly("UPDATE ships SET state_json=json_set(state_json,\'$.voyage.boat.cargo\',0)")',
    'MarketSave_DowngradedV2StaysReadOnlyUntilRealWrite',
    'MarketSave_MultiplePortsAndRepairConserveAllAccounts',
    'MarketSave_PreservesActualV2OpeningAndTurnover',
    'MarketSave_ReplayDoesNotRequireActiveScene',
    'MarketSave_SecondConnectionAndLostAccessRejectCandidate',
    'MarketSave_SilentSubstitutionRollsBack("players","UPDATE players SET money=money+100;")',
    'MarketSave_SilentSubstitutionRollsBack("ships","UPDATE ships SET cargo_json=\'{\\"hides\\":10}\';")',
    'MarketSave_SilentSubstitutionRollsBack("ships","UPDATE ships SET hull=hull-1;")',
    'MarketSave_SilentSubstitutionRollsBack("ships","UPDATE ships SET state_json=json_set(state_json,\'$.voyage.boat.pitch\',4);")',
    'MarketSave_SilentSubstitutionRollsBack("trade_receipts","UPDATE trade_receipts SET order_id=\'different\';")',
    'MarketSave_SilentSubstitutionRollsBack("players","UPDATE trade_receipts SET order_id=\'different\'; UPDATE asset_postings SET source_id=\'different\';")',
    'MarketSave_SilentSubstitutionRollsBack("players","UPDATE players SET money=money+100; UPDATE market_state SET opening_json=json_set(opening_json,\'$.money\',600);")',
    'MarketSave_SilentSubstitutionRollsBack("players","UPDATE trade_receipts SET tick=tick-1,issued=issued-1; UPDATE asset_postings SET tick=tick-1;")',
    'MarketSave_UnauthorizedMemoryCannotBecomeAnOpeningOrPosting("money")',
    'MarketSave_UnauthorizedMemoryCannotBecomeAnOpeningOrPosting("cargo")',
    'MarketSave_UnauthorizedMemoryCannotBecomeAnOpeningOrPosting("hull")',
    'MarketSave_UnknownV2CargoRemainsReadableButCannotUpgrade',
    'MarketSave_UnregisteredDiskChangesBlockAllWrites("UPDATE players SET money=money+100")',
    'MarketSave_UnregisteredDiskChangesBlockAllWrites("UPDATE ships SET cargo_json=\'{\\"hides\\":1}\'")',
    'MarketSave_UnregisteredDiskChangesBlockAllWrites("UPDATE ships SET hull=hull-1")',
    'MarketSave_UnregisteredDiskChangesBlockAllWrites("UPDATE market_state SET rules_version=222")',
    'MarketSave_UnregisteredDiskChangesBlockAllWrites("UPDATE market_state SET opening_json=json_set(opening_json,\'$.ship\',\'other\')")',
    'MarketSave_UnregisteredDiskChangesBlockAllWrites("UPDATE trade_receipts SET order_id=\'different\'")',
    'MarketSave_UnregisteredDiskChangesBlockAllWrites("DELETE FROM asset_postings")',
    'MarketSave_UnregisteredDiskChangesBlockAllWrites("UPDATE asset_postings SET kind=\'unowned_reward\'")',
    'MarketSave_UnregisteredDiskChangesBlockAllWrites("UPDATE asset_postings SET sequence=7")',
    'MarketSave_UnregisteredDiskChangesBlockAllWrites("UPDATE ships SET cargo_json=\'{\\"herbs\\":42}\',state_json=json_set(state_json,\'$.voyage.boat.cargo\',252)")',
    'MarketSave_V2MigrationAndDbWritesRollbackTogether',
    'MarketSave_V3CannotWriteFutureOrUnresolvedDualSave',
)

# 每个新增测试类独立登记。同步更新 D1Acceptance.cs 的最低计数，新增写库夹具还须加入隔离检查。
FIXTURES = {
    "Save.Tests.ProvisionCounterTests": (
        "Counter_TownUsesExistingTillAndOnlyShipStores",
        "Counter_VillageOffersOnlyWaterAndRefillsOnceAtMidnight",
        "Counter_RepaysCurrentShortageBeforeFillingContainers",
        "Counter_DifferentIdsStaleQuotesAndNoResale",
        "Counter_RejectsCapacityMoneyInvalidUnitsAndForgedPrice",
        "Counter_SkiffAwayAndOtherPortCannotTransfer",
        "Counter_RealIsletAndFreeActionsCannotIssuePaidStores",
        "Counter_ChangingSceneDuringCommitRollsBackBothOwners",
        "Counter_MidnightRejectsStillTimedButOutdatedQuote",
        "Counter_PaidOrdersAppearSeparatelyFromFifoAndTax",
        "Counter_BadBackupAndFailedTransactionKeepOldWorld",
        "Counter_OfflineMismatchAndStaleSessionAreRejected",
    ),
    "Save.Tests.PortNewsTests": (
        "News_FirstVisitRevealsOnlyThisCounter",
        "News_RealBuyAndReloadUseCurrentStockAndOfficialForecast",
        "News_DoesNotAdvanceMarketAtMidnight",
        "News_NoRemoteDeskHelmDeckOrLostAccess",
        "News_ReleasedSkiffBlocksSpoofedShore",
        "News_StaleOrReplacedWorldHasNoFacts",
        "News_RightBeforeMidnightIsOldAtNextTick",
        "News_PreservesLastItemAndActualPostingOrder",
        "News_ForeignOrdersAndFutureDataRemainUnknown",
        "News_OnlyPublicHitsAreNearAnIsland",
        "News_RejectsUnfundedAndImpossibleSuggestions",
        "News_DoesNotExposeQuotesWalletOrEventActor",
    ),
    "Save.Tests.SkiffAssistTests": (
        "Assist_FailedClockAndMotherReleaseControl",
        "Assist_GaleCrosswindKeepsWestPierClearWithLowPower",
        "Assist_LowerPowerAndColdRestartUseTheSameLegalInput",
        "Assist_NoGateOrOffsetNeverCreatesAShortcut",
        "Assist_NoPowerAbortsAndStaysOffUntilRequested",
        "Assist_RejectsShallowWaterAndStopsWhenStuck",
        "Assist_ReverseCourseBeforeArrivalWithoutMovingTheBoat",
        "Assist_RoundsEveryIslandThroughExplicitTransfers",
    ),
    "Save.Tests.SkiffSaveTests": (
        "Tender_ActiveNeedsSceneRebind",
        "Tender_ClockMotherAndOwnershipMismatch",
        "Tender_CopiesCannotSubstituteForTheLiveClock",
        "Tender_DeckSnapRequiresRecoveredSameTick",
        "Tender_FirstActivationBackupFailure",
        "Tender_MidStrokeKeepsVelocity",
        "Tender_MissingOrAlteredRecordIsReadOnly",
        "Tender_OffPierColdRoundTrip",
        "Tender_OldTownV1UpgradesWithBackup",
        "Tender_OldVillageV2UpgradesWithBackup",
        "Tender_OnlyOriginalShoreAndFeet",
        "Tender_PayrollRequiresRealReturnAndTransfer",
        "Tender_RealPierCannotUseFalseShoreOrDeckRead",
        "Tender_RecoverRollbackAndRetry",
        "Tender_SpringCannotSupplyButClockContinues",
        "Tender_StaleWorldCannotReplaceBoat",
        "Tender_TruePierStillCannotTradeOrHire",
        "Tender_UnrecordedReturnNeedsOriginalSide",
        "Tender_ValidFormatCannotForgeCaptainOrIsland",
    ),
    "Save.Tests.SkiffTests": (
        "Skiff_DistanceBoundaryStopsCrossIslandShortcut",
        "Skiff_FastTransferAndUnsoundChannelAreRejected",
        "Skiff_OffshoreDepartureAndWestPierRemainLocal",
        "Skiff_RealHullPierAndShoreCannotBeCrossed",
        "Skiff_RequiresAnchoredMotherNearbyCaptainAndFreeRail",
        "Skiff_SnapshotRequiresCorrectMotherClockAndRole",
        "Skiff_ThreePhysicalTripsAndRestore",
        "Skiff_TransferRequiresPhysicalContactOnSamePier",
        "Skiff_WeatherPowerAndUnknownDepthRemainDistinct",
        "Skiff_WorldStepAndMotherAuthorityCannotBeBypassed",
    ),
    "Save.Tests.CampEventTests": (
        "CampEvent_EmberAtEnd",
        "CampEvent_GroveAtEnd",
        "CampEvent_ColdBetweenBothTransactions",
        "CampEvent_MidwayFruitAndLateCompletion",
        "CampEvent_NewLookoutCannotReceiveRest",
        "CampEvent_AbortJustTheEvent",
        "CampEvent_AbortJustTheRest",
    ),
    "Save.Tests.CampRestTests": (
        "Camp_FeetSampleAvoidsSnapshotsAndDetectsMovingAway",
        "Camp_BadBackupExpiredSessionAndCorruptPayloadAreSafe",
        "Camp_CompletionRollbackDoesNotPublishFatigue",
        "Camp_CrossHourColdResumeMatchesUninterruptedWatch",
        "Camp_DistanceSightAndDutyAreRechecked",
        "Camp_IdlePausedOrSkippedTimeCannotGrantRecovery",
        "Camp_ManualCancelAndSameTickExtinguishBothForfeitBonus",
        "Camp_RainStopsFireBeforeRecovery",
        "Camp_RationsAtTheFinalStepTakePriority",
        "Camp_RealWatchRestoresOnlyOffDutyHandsOnce",
    ),
    "Save.Tests.EventSaveTests": (
        "EventSave_AbortedSquallPreservesLiveDuty",
        "EventSave_AbortLeavesNoRewardsAndNormalSaveStillWorks",
        "EventSave_CorruptionCannotBeOverwritten",
        "EventSave_EmbersExtinguishOnlyARealFire",
        "EventSave_ForeignRevisionCancelsCandidate",
        "EventSave_FruitUsesActualPatchAndColdReloadDoesNotGrantTwice",
        "EventSave_HiringAndMarketPreservePassageAndEvents",
        "EventSave_NoReadsOrWritesBeforeAnEligibleHit",
        "EventSave_PaymentAndEarlierIncidentReopenTogether",
        "EventSave_RealAccessIsRequired",
        "EventSave_SilentActorMutationRollsBack",
        "EventSave_SquallReleasesTiredLookoutAndKeepsPlayerHelm",
    ),
    "Save.Tests.VoyageEventTests": (
        "Events_Agitation",
        "Events_AtCooldownBoundaryOneNewAttemptIsAllowed",
        "Events_CommitFailureRollsBackCrewAndSupplies",
        "Events_Embers",
        "Events_FogWatch",
        "Events_ParrotGrove",
        "Events_RationFight",
        "Events_RefusalHistoryStaysPrivateAndUnpaid",
        "Events_RejectMismatchedHistory",
        "Events_Squall",
        "Events_StaleFrameAndRetiredCrewCannotCommit",
        "Events_TavernQuarrel",
        "Events_WreckClue",
    ),
    "Save.Tests.LegacyPayrollTests": (
        "LegacyPayroll_LateMemberStartsPayOnNextVoyageOnly",
        "LegacyPayroll_MissingHandBlocksWriteOffButKeepsVoyageUsable",
        "LegacyPayroll_EmptyDepartureClosesAtZeroAndUnlocksHiring",
        "LegacyPayroll_NativeV2RosterStillRejectsSubstitution",
    ),
    "Save.Tests.CrewPayTests": (
        "Pay_BadAmountsAndDatesDoNotCreateClaims",
        "Pay_CandidateIsIsolatedAndPublishesOnce",
        "Pay_DeltasUseTraitsAndActualClippedValues",
        "Pay_RefusalShareAndRewardUseDifferentFacts",
        "Pay_RejectsForeignLateOrRetiredResponses",
        "Pay_ReloadNeverRepeatsOrRewritesSettlement",
    ),
    "Save.Tests.CrewWatchTests": (
        "Watch_FailedBindingAndReentryAreSideEffectFree",
        "Watch_GrowingRosterPreservesHoursAndRejectsDuplicates",
        "Watch_HourBoundaryPauseAndDuplicateTicks",
        "Watch_JumpMatchesSteppingAndRetryIsIdempotent",
        "Watch_MidHourStartDoesNotChargeEarlierService",
        "Watch_NoSuitableReliefReportsSpecificReason",
        "Watch_PartialHoursTrackOnlyActualDuty",
        "Watch_ProposalDoesNotRelievePreviousOfficer",
        "Watch_RejectsInvalidSnapshotsAndStaleAssignments",
        "Watch_RestoreRetainsPendingTicksAndUsesFreshMembers",
        "Watch_SameTickHandoverCannotFakeRest",
        "Watch_SingleSailorRequiresRealHandover",
        "Watch_SkillPreferenceAndStableTies",
        "Watch_TwoPostPlanDoesNotDoubleBookAnyone",
        "Watch_WeatherFoodAndWaterAffectWorkAndRest",
    ),
    "Save.Tests.HiringTests": (
        "Hiring_NewIdsStayOpaqueAndExistingCrewKeepTheirIdentity",
        "Hiring_DutyOrWriteFailureLeavesOriginalCrew",
        "Hiring_FullRosterPersistsWithProvisions",
        "Hiring_PreviewCannotModifyContractOrRepeat",
    ),
    "Save.Tests.PassageTests": (
        "Passage_CarrySurvivesRealReturnAndReopen",
        "Passage_CostProrationConservesExtremeAndSmallTotals",
        "Passage_PartialSalesConsumeMixedLotsExactlyOnce",
        "Passage_PreexistingHistoryIsUnassignedButCarriesItsBasis",
        "Passage_RenamedSourceRequiresFreshApprovalEvenAtSameRevision",
        "Passage_SamePierLossIsNotAReturn",
        "Passage_StaleRevisionChangedCrewAndNewWorldNeedReview",
        "Passage_TriggerCannotRewriteConfirmationOrPublishOnFailure",
        "Passage_UnknownOpeningDoesNotBecomeProfitAndRepairsCountOnce",
    ),
    "Save.Tests.PayrollTests": (
        "Payroll_DayBoundaryBonusRemainderAndNoOverdraft",
        "Payroll_FaultCannotPublishMoneyRosterOrMemory",
        "Payroll_InsufficientFundsDoNotCreateDebtOrPayTwice",
        "Payroll_MissingCostCannotDistributeProceeds",
        "Payroll_OfflineReceiptPostingAndBalanceMismatchRejectLoad",
        "Payroll_RefusalAndSameIdNeverDuplicateReaction",
        "Payroll_SecondDepartureInvalidatesFirstReturnAndOldQuote",
        "Payroll_WagesPersistAcrossMarketAndOrdinarySave",
    ),
    "Save.Tests.WatchSaveTests": (
        "WatchSave_ColdWriteBeforeBindingPreservesClock",
        "WatchSave_CorruptRecordsBlockLoadAndOverwrite",
        "WatchSave_ExhaustedLookoutIsReleasedWithoutTakingHelm",
        "WatchSave_ExplicitLookoutAndRestAreNotSteering",
        "WatchSave_FailedCommitDoesNotRepublishOrDoubleApply",
        "WatchSave_HiringUsesCandidateAndOriginalShipIdentity",
        "WatchSave_LiveHelmRequiresConfirmedHolder",
        "WatchSave_LookoutReplacedByRealHandOver",
        "WatchSave_MarketAndPassageShareOneClock",
        "WatchSave_OpenAndReadDoNotTouchDisk",
        "WatchSave_RosterGrowthStartsAtJoinTime",
        "WatchSave_ShortageAndWeatherApplyOnFollowingHour",
        "WatchSave_TiredHelmNeedsActualCaptainTakeover",
    ),
    "Navigation.Tests.CoastalWeatherTests": (
        "Coastal_OnlyDryTargetsSplitIntoFiveKinds",
        "Coastal_WindRainAndSunRemainOnOriginalClock",
        "Coastal_PauseJumpAndLargeTicksAreDeterministic",
        "Coastal_SeaLevelDepthAndVelocityUseOneTide",
        "Coastal_CurrentReversesAndSheltersApproaches",
        "Coastal_ActualDriftStopsWhenAnchored",
        "Coastal_TideChangesShallowWaterDecision",
        "Coastal_LoadedBerthsStayFixedAtBothExtremes",
        "Coastal_InvalidCoordinatesAndOffsetsFailClosed",
    ),
    "Save.Tests.SupplyTests": (
        "Supply_IdleAndReadNeverWriteOrCapturePerTick",
        "Supply_OldV3BeginsAtSavedTickBacksUpAndReplays",
        "Supply_SceneDistanceHeightDeckAndAnchorAreMandatory",
        "Supply_ToolImprovesYieldWithoutExceedingCapacity",
        "Supply_SourceDepletionRefreshesOnceAtMidnight",
        "Supply_CatchCookLightAndRainHaveDistinctCosts",
        "Supply_FreshBatchesExpireAndFruitPrecedesRations",
        "Supply_ShortageAndRepaymentSurviveSaveAndReload",
        "Supply_ExtraCrewConsumesOnlyFromNextRation",
        "Supply_FailedFirstBackupPreservesWorldAndBacksOff",
        "Supply_FaultAndRecordMutationRollBackWithoutPublishing",
        "Supply_StaleHostAndDirectStockEditsCannotWrite",
        "Supply_OfflineDamageNeverRegeneratesStockOrHistory",
        "Supply_UnsupportedLegacyStoresArePreviewOnly",
        "Supply_RecheckSceneBeforePublishAndRejectForeignEdits",
        "Supply_MarketAndF5SettleEachIntervalExactlyOnce",
    ),
    "Save.Tests.WeatherSaveTests": (
        "WeatherSave_DiagonalRowingCannotBypassLowStores",
        "WeatherSave_KeepCoastalClockAndMarineState",
        "WeatherSave_OldWorldWithoutVoyageKeepsLegacy",
        "WeatherSave_RejectUnsupportedOnReadAndChangeOnWrite",
    ),
    "Save.Tests.IslandChartTests": (
        "Island_ShoreWithDistantShipCannotEnterPlay",
        "Island_OnlyNewerPlayableSaveOffersReturn",
        "Island_ThreeSitesUseDistinctLandAndBerths",
        "Island_MooringRequiresAnchorClearanceAndStrictRadius",
        "Island_RealStepsStopBeforeEachPierAndBeach",
        "Island_OriginalShoreKeepsBeachRampDockAndGangplank",
        "Island_OriginalShoreCannotClaimVillageCoordinates",
        "Island_ForeignShoreCannotMismatchShipOrSaveHeader",
        "Island_OldSeaOverlapStaysReadOnlyWithoutRelocation",
        "Island_OldClearSeaBesideNewPiersRemainsNavigable",
        "Island_RotatedHullClearsBridgeCornerAndCurvedCoast",
        "Island_NoMarketOnReefOrThroughWrongPortCallback",
    ),
    "Save.Tests.MarketWeatherTests": (
        "Weather_ArchivedIslandTimingsReplayBothPortsAndPreserveMoney",
        "Weather_ChangeRequiresConfirmationEvenWhenRoundedAmountAndIconAreUnchanged",
        "Weather_CounterAndPortNewsAgreeForEveryItemAtHighWind",
        "Weather_FirstBackupFailureCannotPublishAssets",
        "Weather_LegacyJournalUsesActualOldAmountsThenAcceptsNewOrders",
        "Weather_MissingOrChangedProofCannotLoadOrWrite(\"UPDATE asset_postings SET kind='trade-v1'\")",
        "Weather_MissingOrChangedProofCannotLoadOrWrite(\"UPDATE asset_postings SET kind='trade-weather-v2'\")",
        "Weather_MissingOrChangedProofCannotLoadOrWrite(\"UPDATE market_state SET town_json=json_remove(town_json,'$.weatherV1')\")",
        "Weather_MissingOrChangedProofCannotLoadOrWrite(\"UPDATE market_state SET town_json=json_set(town_json,'$.weatherV1[0][3]',99)\")",
        "Weather_MissingOrChangedProofCannotLoadOrWrite(\"UPDATE market_state SET town_json=json_set(town_json,'$.weatherV1[0][4]',0)\")",
        "Weather_MissingOrChangedProofCannotLoadOrWrite(\"UPDATE market_state SET town_json=json_set(town_json,'$.weatherV1[0][5]',0)\")",
        "Weather_MissingOrChangedProofCannotLoadOrWrite(\"UPDATE market_state SET town_json=json_set(town_json,'$.weatherV1[0][6]',11000)\")",
        "Weather_MissingOrChangedProofCannotLoadOrWrite(\"UPDATE trade_receipts SET gross=gross+1\")",
        "Weather_MissingOrChangedProofCannotLoadOrWrite(\"UPDATE trade_receipts SET issued=issued-1\")",
        "Weather_OldThreeWeatherWorldDoesNotGainCoastalFog",
        "Weather_SameObservationRepricesBothSidesWithoutChangingLedger(180,Normal,10000)",
        "Weather_SameObservationRepricesBothSidesWithoutChangingLedger(24000,LowVisibility,10800)",
        "Weather_SameObservationRepricesBothSidesWithoutChangingLedger(3000,Rain,10400)",
        "Weather_SameObservationRepricesBothSidesWithoutChangingLedger(33000,HighWind,11200)",
        "Weather_SameObservationRepricesBothSidesWithoutChangingLedger(6000,Normal,10000)",
    ),
    "Economy.Tests.ShipyardEstimateTests": (
        "Estimate_AllowanceUsesAgeAndCondition(0,0,0)",
        "Estimate_AllowanceUsesAgeAndCondition(0,60,225)",
        "Estimate_AllowanceUsesAgeAndCondition(19,60,225)",
        "Estimate_AllowanceUsesAgeAndCondition(20,29,107)",
        "Estimate_AllowanceUsesAgeAndCondition(20,30,111)",
        "Estimate_AllowanceUsesAgeAndCondition(20,60,222)",
        "Estimate_AllowanceUsesAgeAndCondition(700,60,120)",
        "Estimate_AllowanceUsesAgeAndCondition(int.MaxValue,60,120)",
        "Estimate_InvalidInputsAreRefused",
        "Estimate_RefitRoundsUpAndCannotCreateChange",
        "Estimate_ShortfallChangeAndNoProfitableReturn",
    ),
    "Navigation.Tests.HullTrialTests": (
        "Catalog_CoversFiveTypesWithoutChangingTwoSaveSeeds",
        "Damage_LeakPumpAndSinkingAreIsolatedFromTheOriginalSurvey",
        "Draft_IncreasesWithMassAndNeverAdmitsOverload",
        "Heel_ThresholdsAreStrictOnBothSides(-1)",
        "Heel_ThresholdsAreStrictOnBothSides(1)",
        "Trial_AllDesignsUseTheSameWindAndRespondToTheRudder",
        "Trial_SailsAndWaterInfluenceTheSameDynamics",
        "Trial_SmallBoatAndSavedMotionMatchUnderVariableWeather",
    ),
    "Navigation.Tests.ShipyardPlanTests": (
        "Yard_AssessesFreshHullWithoutApplyingATransfer",
        "Yard_DowngradeCannotDismissCrewOrDiscardCargoAndGuns",
        "Yard_OneRefitCannotIncreaseSmallBoatCargoOrRepairHull",
        "Yard_RejectsMissingAuthorityOrInsufficientClearance",
    ),
    "Ecology.Tests.FaunaTests": (
        "Fauna_CullingDisabledAndReentryDoNotCreateNewTracksOrQueries",
        "Fauna_DepthVisibilityAndLongTicksRemainBounded",
        "Fauna_DolphinsEscortMovingBoatAndResumeExactlyFromSavedPose",
        "Fauna_FieldRejectsMissingOrUnsynchronisedInputs",
        "Fauna_MacawsLeadTowardTheExistingGroveAndMantasLeap",
        "Fauna_SharkUsesOnlyLocalFreshBloodAndYieldsToDanger",
        "Fauna_ShoreSpeciesReactToHabitatTimeAndDistance",
        "Fauna_StrongWindSuppressesDolphinLeapsAndLocalWavesMoveTheBody",
        "Fauna_WhaleCorridorIsPeriodicAndIndependentOfObserver",
    ),
    "Navigation.Tests.SailComparisonTests": (
        "Comparison_BatchingAndOrderDoNotBiasResults",
        "Comparison_NoAutomaticRunAndBoundedBatches",
        "Comparison_ObservedTrialMatchesSingleBoatInputs(False,0,2.558459249d,4.020768353d,757.313282d,1068.739748d)",
        "Comparison_ObservedTrialMatchesSingleBoatInputs(False,180,2.558459249d,4.020738713d,754.472279d,1068.107243d)",
        "Comparison_ObservedTrialMatchesSingleBoatInputs(True,0,1.732211183d,3.32554674d,507.041886d,763.424153d)",
        "Comparison_ObservedTrialMatchesSingleBoatInputs(True,180,1.732211183d,3.324497777d,503.541763d,762.347577d)",
        "Comparison_RejectsUnavailableSurveyAndLeavesLiveClockAlone",
        "Comparison_RouteIncludesLeewayAndMatchesDirectIntegration(False)",
        "Comparison_RouteIncludesLeewayAndMatchesDirectIntegration(True)",
    ),
    "Survival.Tests.WatchHealthTests": (
        "Ration_DirectFruitAndPaidStoresRemainDistinctFromStocks",
        "Ration_ExpiryPrecedesMealAndCatchIsNotFreshFoodServed",
        "Ration_LateFreshFoodIsCountedOnceAndCannotReplaceTheNextMeal",
        "Ration_OnlyDirectDebtSettlementCountsFreshCookedFood",
        "Ration_StaffJoinedAfterMealAndCorruptReceiptsCannotRewriteEarlierCoverage",
        "Watch_DryStoresCanStallButRecoveryAndReplayAreNonDestructive",
        "Watch_GrayTideNeedsBothTheLowStatAndTheGameExposure(100.0f,4,False)",
        "Watch_GrayTideNeedsBothTheLowStatAndTheGameExposure(29.0f,1,False)",
        "Watch_GrayTideNeedsBothTheLowStatAndTheGameExposure(29.0f,4,True)",
        "Watch_GrayTideNeedsBothTheLowStatAndTheGameExposure(30.0f,4,False)",
        "Watch_OnlyASeparateAvailableMedicCanOfferSupport",
        "Watch_ReadsRealRationFightOutcomeWithoutApplyingTheExistingCostAgain(False)",
        "Watch_ReadsRealRationFightOutcomeWithoutApplyingTheExistingCostAgain(True)",
        "Watch_RejectsRepeatedOutOfOrderCrossWorldAndWrongMemberInputs",
        "Watch_RestAndCabinRequireCompletedParticipationAndHerbRequestGivesNoFreePoints",
    ),
    "Save.Tests.RationSummaryTests": (
        "Summary_HistoryPendingCommitAndReloadAreDistinct",
        "Summary_LegacyReadDoesNotMigrateOrStartAHistory",
        "Summary_PriorDebtRepaymentIsNotPartOfTheNextMeal",
        "Summary_RawFishCanSpoilWithoutAnyFreshPortion",
        "Summary_RefusesExternalRevisionAndAlteredReceipts(\"UPDATE save_revision SET revision=revision || '_other'\")",
        "Summary_RefusesExternalRevisionAndAlteredReceipts(\"UPDATE ships SET state_json=json_set(state_json,'$.survival.history[0][3]',9)\")",
        "Summary_RefusesExternalRevisionAndAlteredReceipts(\"UPDATE ships SET supplies_json=json_set(supplies_json,'$.fruit',6)\")",
        "Summary_RejectsForeignThreadNullHostAndSwitchDuringCapture",
        "Summary_TruncatesOnlyToLastThreeCompletedMeals",
    ),
    "Ecology.Tests.FaunaCrossingTests": (
        "Crossing_AnchoredHullAndKnownBottomMustBothFit(GreenTurtle,100,278,442,0.32d,0.32d,0.6d)",
        "Crossing_AnchoredHullAndKnownBottomMustBothFit(Humpback,106054,280,166,1.576d,1.64d,5.2d)",
        "Crossing_AnchoredHullAndKnownBottomMustBothFit(Manta,500,593,288,0.6d,0.6d,1.4d)",
        "Crossing_AnchoredHullAndKnownBottomMustBothFit(ReefShark,300,313,394,0.466d,0.288d,1.4d)",
        "Crossing_RecordedApproachKeepsWhaleBelowKeelWithoutMovingItsTrack(106025,281.746585d,168.8392d)",
        "Crossing_RecordedApproachKeepsWhaleBelowKeelWithoutMovingItsTrack(106054,281.350208d,168.5651956d)",
        "Crossing_SurfaceAndKnownBottomLeaveRoomForTheWhale",
        "Crossing_TransitionIsContinuousAndFarBoatKeepsOriginalPose",
    ),
    "Save.Tests.DeliveryTests": (
        "Transfer_AwaySloopCannotPublishDetachedTownPose",
        "Transfer_CancelAndNewPreviewRevokeApproval",
        "Transfer_CargoMemoryAndCoinsContinueWithNewPhysics",
        "Transfer_ExactFundsAdmitted",
        "Transfer_ExternalRevisionCannotOverwriteOtherWorld",
        "Transfer_FailedBackupRefusesPurchase",
        "Transfer_FailedWriteOrReadbackRollsBackWholeOrder(\"BEFORE INSERT ON ships WHEN NEW.ship_type_id='sloop' BEGIN SELECT RAISE(ABORT,'blocked'); END\")",
        "Transfer_FailedWriteOrReadbackRollsBackWholeOrder(\"AFTER INSERT ON ships WHEN NEW.ship_type_id='sloop' BEGIN UPDATE ships SET hull=59; END\")",
        "Transfer_FailedWriteOrReadbackRollsBackWholeOrder(\"AFTER INSERT ON players BEGIN UPDATE players SET money=money+1; END\")",
        "Transfer_FailedWriteOrReadbackRollsBackWholeOrder(\"AFTER INSERT ON crew_agents BEGIN UPDATE crew_agents SET name='other'; END\")",
        "Transfer_MustBeAtSameCounterAndWithinQuoteTime",
        "Transfer_QuoteExpiresOnFirstTickOfNextMarketDay",
        "Transfer_RejectsLostPurchaseEvidence",
        "Transfer_StarterCannotSpendAndPreviewDoesNotWrite",
    ),
    "Navigation.Tests.SloopHandlingTests": (
        "Handling_ShiftTurnRespectsAuthorityStoresAndSharedEffort",
        "Handling_SternSweepCanTurnAfterClearingPier(0,-1)",
        "Handling_SternSweepCanTurnAfterClearingPier(0,1)",
        "Handling_SternSweepCanTurnAfterClearingPier(9000,-1)",
        "Handling_SternSweepCanTurnAfterClearingPier(9000,1)",
    ),
    "Navigation.Tests.SloopNavigationTests": (
        "LiveBoat_AllBerthsMatchGateAndNoHelmIsAssigned",
        "LiveBoat_DynamicPierClearanceIncludesSternAndStrictLimits",
        "LiveBoat_FullLoadChangesDraftAndRowingInertia",
        "LiveBoat_MassAndTrialOnlyTypesAreRejected",
        "LiveBoat_ShipTypeControlsBothFreightChecksAndTradeCandidate",
        "LiveBoat_SloopUsesIdenticalForcesAndRestoresMidLeg(0)",
        "LiveBoat_SloopUsesIdenticalForcesAndRestoresMidLeg(180)",
        "LiveBoat_SloopUsesIdenticalForcesAndRestoresMidLeg(9000)",
        "LiveBoat_SnapshotVersionAndIdentityMustAgree",
    ),
    "Save.Tests.SloopFishingTests": (
        "SloopFishing_HelmShoreAndUnanchoredStayBlocked",
        "SloopFishing_RealDeckAndTaperedEndsUseLocalCoordinates",
        "SloopFishing_ReleasedHelmCanCastOnceAndReload",
    ),
    "Ecology.Tests.SloopFaunaTests": (
        "Sloop_BowEscortsAreOutsideTheOccupiedVolumeIncludingDuringAlarm",
        "Sloop_KeelAndBottomClearanceUseRealHull(Humpback,106054,281,167,14.7d,1.576d,1.64d,5.2d)",
        "Sloop_KeelAndBottomClearanceUseRealHull(ReefShark,300,313,394,9.5d,0.466d,0.288d,2)",
        "Sloop_KeelAndBottomClearanceUseRealHull(Manta,500,593,288,11,0.6d,0.6d,2)",
        "Sloop_KeelAndBottomClearanceUseRealHull(GreenTurtle,100,278,442,8.9d,0.32d,0.32d,2)",
    ),
    "Save.Tests.HullDamageTests": (
        "Damage_AdriftCargoExpiresAtThreeDaysAndCannotBeTakenFromShore",
        "Damage_CollisionRepairAndBailSurviveReload",
        "Damage_FailedImpactCannotBeSkippedOrPostedTwice",
        "Damage_FailedSafetyBackupLeavesOldWorldAndRetries",
        "Damage_LeavingAnchorInterruptsUnfinishedPatch",
        "Damage_ModifiedStateNotAccepted(\"UPDATE ships SET state_json=json_set(state_json,'$.hullConditionV1.water',1)\")",
        "Damage_ModifiedStateNotAccepted(\"UPDATE ships SET state_json=json_remove(state_json,'$.hullConditionV1')\")",
        "Damage_ModifiedStateNotAccepted(\"UPDATE ships SET state_json=json_set(state_json,'$.tilt',5)\")",
        "Damage_ModifiedStateNotAccepted(\"DELETE FROM asset_postings WHERE kind='hull-v1'\")",
        "Damage_SameTickOldHelmCannotReplaceLiveAnchorage",
        "Damage_SinkingTowAndRecoverOnce",
        "Damage_StaleWorldCannotRetryOrClaimRepair",
    ),
    "Navigation.Tests.FloodLoadTests": (
        "Flood_AdditionalDraftCanGroundAnAnchoredVesselButCannotCreateImpact(\"small_fishing\")",
        "Flood_AdditionalDraftCanGroundAnAnchoredVesselButCannotCreateImpact(\"sloop\")",
        "Flood_CurrentsUseRelativeWaterSpeedAndRollStaysInsideSaveBounds(\"small_fishing\")",
        "Flood_CurrentsUseRelativeWaterSpeedAndRollStaysInsideSaveBounds(\"sloop\")",
        "Flood_UsesSurveyRangeWithoutChangingCargoOrSnapshot(\"small_fishing\")",
        "Flood_UsesSurveyRangeWithoutChangingCargoOrSnapshot(\"sloop\")",
        "Flood_WetVesselAcceleratesAndTurnsMoreSlowlyAndReplaysWithExternalState(\"small_fishing\")",
        "Flood_WetVesselAcceleratesAndTurnsMoreSlowlyAndReplaysWithExternalState(\"sloop\")",
        "Impact_ActualTownPierFromLoadedBoatAtGale",
        "Impact_SeabedUsesOnlyMeasuredDepthAndMovingBoat(-1)",
        "Impact_SeabedUsesOnlyMeasuredDepthAndMovingBoat(0)",
        "Impact_SeabedUsesOnlyMeasuredDepthAndMovingBoat(1)",
        "Impact_StaticObstacleUsesGroundSpeedAndCannotRepeatUnderContinuedThrust",
    ),
    "Save.Tests.RefitTransactionTests": (
        "Workshop_AnotherWindowRequiresReloadAndCannotCharge",
        "Workshop_ExactChargeBoundary(35,False)",
        "Workshop_ExactChargeBoundary(36,True)",
        "Workshop_MissingEquipmentReceiptIsNotLoadable",
        "Workshop_NewBoatPumpAndFreeRemovalKeepHistory",
        "Workshop_OnlyActiveCounterCanCommitReviewedWork",
        "Workshop_QuoteExpiresAtMidnight",
        "Workshop_RackCapacitySurvivesReloadAndRequiresUnloading",
        "Workshop_SaleResetsPumpButRetainsCapitalSpending",
        "Workshop_SettledTradeInvalidatesOldQuote",
        "Workshop_TransactionFailureKeepsCurrentWorld(\"BEFORE INSERT ON ships BEGIN SELECT RAISE(ABORT,'refused'); END\")",
        "Workshop_TransactionFailureKeepsCurrentWorld(\"AFTER INSERT ON ships BEGIN UPDATE ships SET upgrades_json='{}'; END\")",
        "Workshop_TransactionFailureKeepsCurrentWorld(\"AFTER INSERT ON players BEGIN UPDATE players SET money=123; END\")",
    ),
    "Navigation.Tests.LiveRefitTests": (
        "Canvas_RebindMatchesTrialAndNeverExtendsThePhysicalSnapshot",
        "Plan_RejectsASecondFittingAndKeepsPortAndDamageChecksOnRemoval",
        "Pump_BalancedOrSmallerLeakStillNeedsPatch(\"small_fishing\",60,27)",
        "Pump_BalancedOrSmallerLeakStillNeedsPatch(\"sloop\",150,66)",
        "Pump_EarlyDryClearsManualWorkBeforeItsNextPulse",
        "Pump_NetRateAndDryingOnTheOriginalClock(\"small_fishing\",60,7)",
        "Pump_NetRateAndDryingOnTheOriginalClock(\"sloop\",150,18)",
        "Racks_AuthorizeExtraSlotsOnlyOnFittedShipIncludingSalvage",
        "Racks_SalvageRechecksCapacityWhenTheWorkCompletes(True,Recovered)",
        "Racks_SalvageRechecksCapacityWhenTheWorkCompletes(False,Interrupted)",
        "Upgrade_DecodesOnlyOneAndDoesNotRewriteOldKeys(\"small_fishing\",BilgePump,\"hull\")",
        "Upgrade_DecodesOnlyOneAndDoesNotRewriteOldKeys(\"sloop\",BilgePump,\"hull\")",
        "Upgrade_DecodesOnlyOneAndDoesNotRewriteOldKeys(\"sloop\",CargoRacks,\"cargoRacks\")",
        "Upgrade_DecodesOnlyOneAndDoesNotRewriteOldKeys(\"sloop\",Sailcloth,\"sail\")",
        "Upgrade_InvalidStateCannotBeLaunderedByRemovingAnItem",
    ),
    "Save.Tests.PumpHostTests": (
        "EarlyDryRetryDoesNotSpendTwice",
        "Midnight(10,False)",
        "Midnight(10,True)",
        "Midnight(40,False)",
        "OffsetLeakStillRequiresPatch",
        "WreckTowAndRecoverFullCargo",
    ),
    "Combat.Tests.CombatObservationTests": (
        "Battery_GunnerEligibilityComesFromTheSameMember(75,100,60,60,Allowed)",
        "Battery_GunnerEligibilityComesFromTheSameMember(80,100,60,60,TooTired)",
        "Battery_GunnerEligibilityComesFromTheSameMember(10,29,60,60,Unfit)",
        "Battery_GunnerEligibilityComesFromTheSameMember(10,80,19,60,Refused)",
        "Battery_GunnerEligibilityComesFromTheSameMember(10,80,60,14,Refused)",
        "Battery_RejectsImpostorsAndDoubleBooking",
        "Battery_VerifiesRegistryAndNeverInfersHistoricalAmmunition",
        "Battery_WatchAndLookoutCannotFillStations",
        "Rules_NoPublicConstructorCanIssueCommandsOrInventCrew",
        "Shipboard_TwoPhysicalVesselsUseTheSameWeatherAndRosterWithoutPublishingAnyChange",
        "Sight_RejectsStaleMissingOrAmbiguousContactsAndForeignWeather",
        "Sight_UsesPartsOfTheRealIslandAndOtherHullOutlines",
        "Sight_UsesSignedGameBearingAndCurrentWeather",
    ),
    "Combat.Tests.BattleStateTests": (
        "SameTickFireUsesBothGunnersAndCanRetryFromTheUnchangedInput",
        "MovingOneGunnerPausesLeftAndCannotFireFromVacantSide",
        "SpecialShotRebindsCooldownAndDoesNotDirectlyChangeActors(2)",
        "SpecialShotRebindsCooldownAndDoesNotDirectlyChangeActors(3)",
        "BoardingRequiresContinuousClearanceSpeedAndAnEligibleParty",
        "PromptCanBeUsedOnceWithAnUnambiguousSettlement(Accept,Prize)",
        "PromptCanBeUsedOnceWithAnUnambiguousSettlement(Release,Release)",
        "PromptCanBeUsedOnceWithAnUnambiguousSettlement(Surrender,Release)",
        "LatePromptDrawsThreeRoundsNoExtraOpportunities",
        "DefeatAndRetreatRequireActualShipConditions",
        "SurrenderThresholdAndTimeoutAndWreckPrecedence",
        "InvalidFrameAndDuplicateIntentCannotSkipThePhysicsClock",
        "DecodeRejectsCounterPartyClockProgressAndInventorySubstitution",
        "IncomingSolidProvidesFullRequestEvenForPatchedZeroHull(150,138)",
        "IncomingSolidProvidesFullRequestEvenForPatchedZeroHull(5,0)",
        "IncomingSolidProvidesFullRequestEvenForPatchedZeroHull(0,0)",
        "EnemyRetreatPersistsButNeverAutomaticallyAwardsGoods",
        "LegalButMissedBroadsideStillConsumesAnItem",
        "ThirdRoundAndSurrenderCanBeRestoredWithTwoFighters",
        "RetreatCannotStartAnAutomaticBoardingRoundOnTheDecisionTick(49)",
        "RetreatCannotStartAnAutomaticBoardingRoundOnTheDecisionTick(50)",
        "MooringPrecedesSimultaneousFireButNotOwnWreck(False,False,Escape)",
        "MooringPrecedesSimultaneousFireButNotOwnWreck(False,True,Escape)",
        "MooringPrecedesSimultaneousFireButNotOwnWreck(True,False,Wreck)",
        "MooringPrecedesSimultaneousFireButNotOwnWreck(True,True,Wreck)",
        "MooringClearsPendingSurrenderAndReturnsLoadedRounds",
        "MooringDuringBoardingEndsWithoutFinishingOrWoundingAnyone",
    ),
    "Save.Tests.SeaActionTests": (
        "Encounter_FishingSurrendersThreeItemsExactlyOnce",
        "Encounter_OutfitLoadResumeAndTakePrize",
        "Encounter_FailedSettlementFreezesExactStep",
        "Encounter_PartialLoadExpiresWithoutInventingARefund",
        "Encounter_RejectsChangedRivalWithoutRewritingCheckpoint",
    ),
    MARKET_SAVE: MARKET_SAVE_REQUIRED,
    "Save.Tests.PortWarrantTests": (
        "Flags_MiddayChangeInvalidatesPriorExport",
        "Flags_StoredWarrantAndTaxRecomputeFromSupply",
        "Flags_SeizureReleasesByTimeAndRecordsFineSeparately",
        "Flags_WatchBoundaryDoesNotSilentlyChangeConsent",
        "Flags_CancelExpiredRemoteAndReplayCannotPost",
        "Flags_FailedPostDoesNotAffectCargoOrStanding",
        "Flags_LegacyNamesSurviveAndExternalEditsAreRejected",
        "Flags_RejectsCorruptReputation",
        "Flags_RejectsMissingPolicyEvidence",
        "Flags_FourAuthoritiesObserveOneClock",
        "Flags_IgnoreLegacyCollisionUntilFirstGovernedOrder",
        "Flags_OffshoreCannotReceiveStanding",
        "Flags_NormalTradeStillReplaysAfterFirstWarrant",
        "Flags_NoOldPriceBypassAfterFirstWarrant",
    ),
    "Save.Tests.PatrolTests": (
        "Search_FineTakesBothLotsOnlyOnce",
        "Search_CustodyPreservesExactDeadline",
        "Search_PapersReleaseLawfulFreight",
        "Search_PhysicalFailureRollsBackBothShips",
        "Search_ChangedPositionCannotResume",
        "Search_SwappedPenaltyCannotResume",
        "Search_RejectsWrongShipAndDuplicateHost",
        "Search_RefusesBeforeApproachAndAfterStandDown",
        "Search_InsolventSkipperCanWait",
        "Search_RejectsMissingJournalAndInvalidLeg",
        "Search_InitialWriteRetriesWithoutMoving",
        "Search_MoveCancelsPendingConsent",
        "Search_CustodySurvivesPatrolChange",
    ),
    "Save.Tests.PortAccessTests": (
        "Port_ExactMooringLimits",
        "Port_RequiresShoreCounterAndClearView",
        "Port_RejectsNonFiniteCoordinates",
        "Port_OnlyAuthorizedOrderCanSettle",
        "Port_StockAndLoadProjection",
    ),
    "Save.Tests.MigrationTests": (
        "Migration_V1BacksUpBeforePublish",
        "Migration_V2KeepsCargoAndCrew",
        "Migration_UnknownGoodsStayReadOnly",
        "Migration_RejectsOverCapacityAndWrongMass",
        "Migration_RejectsIncompatibleHull",
        "Migration_BackupFailurePreservesOldFile",
        "Migration_CommitFailureLeavesVerifiedBackup",
        "Migration_StaleApprovalAndDualPathRefuse",
        "Migration_WalCopyContainsCommittedChanges",
        "Migration_CurrentSaveCannotBeUpgradedAgain",
    ),
    "Save.Tests.CrewRecruitmentTests": (
        "Recruitment_QuotasAndExclusionsAcrossSeeds",
        "Recruitment_PrimarySkillsPersistWhenRolesChange",
        "Recruitment_EveryTraitHasAnObservableEffect",
        "Recruitment_WorkAndRestAreDirectional",
        "Recruitment_EventInputsRemainSeparateFromWarning",
        "Recruitment_LegacyTraitsAreNeverRerolled",
    ),
    MARKET: MARKET_REQUIRED,
    FIXTURE: REQUIRED, NAVIGATION: NAVIGATION_REQUIRED, VESSEL: VESSEL_REQUIRED,
    VOYAGE: VOYAGE_REQUIRED, CREW: CREW_REQUIRED, ORDERS: ORDERS_REQUIRED,
}


def verify_report(path):
    report = ET.parse(path).getroot()
    if report.tag != "test-run" or report.find("./test-suite/properties/property[@name='platform'][@value='EditMode']") is None:
        raise ValueError("Expected an EditMode test-run")
    cases = report.findall(".//test-case")
    if not cases or any(node.get("result") != "Passed" for node in [report, *report.iter("test-suite"), *cases]):
        raise ValueError("Empty run, failed suite or non-passing case")
    for key in ("testcasecount", "total", "passed", "skipped", "failed", "inconclusive"):
        expected = len(cases) if key in ("testcasecount", "total", "passed") else 0
        if report.get(key) != str(expected):
            raise ValueError(f"Inconsistent {key}: expected {expected}, got {report.get(key)}")
    names = Counter(case.get("fullname") for case in cases)
    missing = [name for fixture, methods in FIXTURES.items() for name in methods if fixture + "." + name not in names]
    if missing or None in names or "" in names or any(count != 1 for count in names.values()):
        raise ValueError(f"Missing tests {missing} or duplicate/unnamed cases")
    for case in cases:
        name = case.get("fullname")
        fixture = name.split("(", 1)[0].rsplit(".", 1)[0]
        if fixture in FIXTURES:
            short = name[len(fixture) + 1:]
            method = short.split("(", 1)[0]
            if (case.get("classname") != fixture or case.get("methodname") != method
                    or case.get("name") != short):
                raise ValueError(f"Unexpected fixture, method or instance: {name}")
    expected_count = sum(map(len, FIXTURES.values()))
    return {"passed": len(cases), "required": expected_count, "original": len(ORIGINAL),
            "testStarted": report.get("start-time"), "durationSeconds": report.get("duration")}


def verify_core(run, work):
    source = GAME / "AgentCore"
    mirror = GAME / "Assets/Scripts/Agent/AgentCore"
    for name in {p.name for d in (source, mirror) for p in d.glob("*.cs")}:
        if (source / name).read_bytes() != (mirror / name).read_bytes():
            raise ValueError(f"AgentCore mirror mismatch: {name}")
        shutil.copyfile(source / name, work / name)
    shutil.copyfile(source / "AgentCore.csproj", work / "AgentCore.csproj")
    shutil.copytree(GAME / "Assets/Scripts/Systems/Crew", work / "Crew", ignore=shutil.ignore_patterns("*.meta"))
    version = run(["dotnet", "--version"]).strip()
    run(["dotnet", "build", "--nologo"])
    output = run(["dotnet", "run", "--no-build", "--", "--mock"], "stats\n出港前先检查船帆\nstats\nexit\n")
    tests = re.findall(r"^\[OK\] (.+)$", output, re.M)
    if (len(set(tests)) < 17 or "[FAIL]" in output or "[EX]" in output
            or re.findall(r"^\s*affinity = (\S+)", output, re.M) != ["0", "1"]):
        raise ValueError("Incomplete AgentCore tests or unexpected Mock affinity")
    run([sys.executable, "-u", CHECKER, "--core", "--replies-only"])
    return {"dotnet": version, "tests": len(tests), "mockAffinity": [0, 1]}


# 每项 EditMode 存档夹具必须先绑定到独立临时路径。
SAVE_GUARDS = {
    "PatrolTests": ("Path.GetTempPath()", "SaveSystem.DbPath = file;",
                    "SaveSystem.LegacyDbPath = null;", "Assert.AreEqual(file, SaveSystem.ResolveDbPath())",
                    "Assert.IsFalse(File.Exists(file))"),
    "PortWarrantTests": ("Path.GetTempPath()", "SaveSystem.DbPath = file;",
                         "SaveSystem.LegacyDbPath = null;", "Assert.AreEqual(file, SaveSystem.ResolveDbPath())",
                         "Assert.IsFalse(File.Exists(file))"),
    "SeaActionTests": ("Path.GetTempPath()", "SaveSystem.DbPath = file;",
                       "SaveSystem.LegacyDbPath = null;", "Assert.AreEqual(file, SaveSystem.ResolveDbPath())",
                       "Assert.IsFalse(File.Exists(file))"),
    "PumpHostTests": ("Path.GetTempPath()", "SaveSystem.DbPath = file;",
                      "SaveSystem.LegacyDbPath = null;", "Assert.AreEqual(file, SaveSystem.ResolveDbPath())",
                      "Assert.IsFalse(File.Exists(file))"),
    "RefitTransactionTests": ("Path.GetTempPath()", "SaveSystem.DbPath = file;",
                              "SaveSystem.LegacyDbPath = null;", "Assert.AreEqual(file, SaveSystem.ResolveDbPath())",
                              "Assert.IsFalse(File.Exists(file))"),
    "HullDamageTests": ("Path.GetTempPath()", "SaveSystem.DbPath = file;",
                        "SaveSystem.LegacyDbPath = null;", "Assert.AreEqual(file, SaveSystem.ResolveDbPath())",
                        "Assert.IsFalse(File.Exists(file))"),
    "DeliveryTests": ("Path.GetTempPath()", "SaveSystem.DbPath = file;",
                      "SaveSystem.LegacyDbPath = null;", "Assert.AreEqual(file, SaveSystem.ResolveDbPath())",
                      "Assert.IsFalse(File.Exists(file))"),
    "SloopFishingTests": ("Path.GetTempPath()", "SaveSystem.DbPath = file;",
                          "SaveSystem.LegacyDbPath = null;", "Assert.AreEqual(file, SaveSystem.ResolveDbPath())",
                          "Assert.IsFalse(File.Exists(file))"),
    "RationSummaryTests": ("Path.GetTempPath()", "SaveSystem.DbPath = file;",
                           "SaveSystem.LegacyDbPath = null;", "Assert.AreEqual(file, SaveSystem.ResolveDbPath())",
                           "Assert.IsFalse(File.Exists(file))"),
    "MarketWeatherTests": ("Path.GetTempPath()", "SaveSystem.DbPath = file;",
                           "SaveSystem.LegacyDbPath = null;", "Assert.AreEqual(file, SaveSystem.ResolveDbPath())",
                           "Assert.IsFalse(File.Exists(file))"),
    "ProvisionCounterTests": ("Path.GetTempPath()", "SaveSystem.DbPath = _file;",
                        "SaveSystem.LegacyDbPath = null;",
                        "Assert.AreEqual(_file, Path.GetFullPath(SaveSystem.ResolveDbPath()))",
                        "Assert.IsFalse(File.Exists(_file))"),
    "PortNewsTests": ("Path.GetTempPath()", "SaveSystem.DbPath = _file;",
                        "SaveSystem.LegacyDbPath = null;",
                        "Assert.AreEqual(_file, Path.GetFullPath(SaveSystem.ResolveDbPath()))",
                        "Assert.IsFalse(File.Exists(_file))"),
    "SkiffSaveTests": ("Path.GetTempPath()", "SaveSystem.DbPath = _file;",
                       "SaveSystem.LegacyDbPath = null;",
                       "Assert.AreEqual(_file, Path.GetFullPath(SaveSystem.ResolveDbPath()))",
                       "Assert.IsFalse(File.Exists(_file))"),
    "CampEventTests": ("Path.GetTempPath()", "SaveSystem.DbPath = _file;",
                       "SaveSystem.LegacyDbPath = null;",
                       "Assert.AreEqual(_file, Path.GetFullPath(SaveSystem.ResolveDbPath()))",
                       "Assert.IsFalse(File.Exists(_file))"),
    "EventSaveTests": ("Path.GetTempPath()", "SaveSystem.DbPath = _file;",
                     "SaveSystem.LegacyDbPath = null;",
                     "Assert.AreEqual(_file, Path.GetFullPath(SaveSystem.ResolveDbPath()))",
                     "Assert.IsFalse(File.Exists(_file))"),
    "CampRestTests": ("Path.GetTempPath()", "SaveSystem.DbPath = _file;",
                     "SaveSystem.LegacyDbPath = null;",
                     "Assert.AreEqual(_file, Path.GetFullPath(SaveSystem.ResolveDbPath()))",
                     "Assert.IsFalse(File.Exists(_file))"),
    "LegacyPayrollTests": ("Path.GetTempPath()", "SaveSystem.DbPath = _file;",
                           "SaveSystem.LegacyDbPath = null;",
                           "Assert.AreEqual(_file, Path.GetFullPath(SaveSystem.ResolveDbPath()))",
                           "Assert.IsFalse(File.Exists(_file))"),
    "PayrollTests": ("Path.GetTempPath()", "SaveSystem.DbPath = _file;",
                     "SaveSystem.LegacyDbPath = null;",
                     "Assert.AreEqual(_file, Path.GetFullPath(SaveSystem.ResolveDbPath()))",
                     "Assert.IsFalse(File.Exists(_file))"),
    "HiringTests": ("Path.GetTempPath()", "SaveSystem.DbPath = _file;",
                     "SaveSystem.LegacyDbPath = null;",
                     "Assert.AreEqual(_file, Path.GetFullPath(SaveSystem.ResolveDbPath()))",
                     "Assert.IsFalse(File.Exists(_file))"),
    "PassageTests": ("Path.GetTempPath()", "SaveSystem.DbPath = _file;",
                     "SaveSystem.LegacyDbPath = null;",
                     "Assert.AreEqual(_file, Path.GetFullPath(SaveSystem.ResolveDbPath()))",
                     "Assert.IsFalse(File.Exists(_file))"),
    "WatchSaveTests": ("Path.GetTempPath()", "SaveSystem.DbPath = _file;",
                     "SaveSystem.LegacyDbPath = null;",
                     "Assert.AreEqual(_file, Path.GetFullPath(SaveSystem.ResolveDbPath()))",
                     "Assert.IsFalse(File.Exists(_file))"),
    "SupplyTests": ("Path.GetTempPath()", "SaveSystem.DbPath = _file;",
                       "Assert.AreEqual(_file, Path.GetFullPath(SaveSystem.ResolveDbPath()))",
                       "Assert.IsFalse(File.Exists(_file))"),
    "WeatherSaveTests": ("Path.GetTempPath()", "SaveSystem.DbPath = _file;",
                       "Assert.AreEqual(_file, Path.GetFullPath(SaveSystem.ResolveDbPath()))",
                       "Assert.IsFalse(File.Exists(_file))"),
    "IslandChartTests": ("Path.GetTempPath()", "SaveSystem.DbPath = _file;",
                         "Assert.AreEqual(_file, Path.GetFullPath(SaveSystem.ResolveDbPath()))",
                         "Assert.IsFalse(File.Exists(_file))"),
    "SaveSystemTests": ("Path.GetTempPath()", "SaveSystem.DbPath = _dbPath;",
                        "SaveSystem.ResolveDbPath()", "Assert.AreEqual(Path.GetFullPath(_dbPath), resolved)",
                        "Assert.IsFalse(File.Exists(resolved)"),
    "VoyageSaveTests": ("Path.GetTempPath()", "SaveSystem.DbPath = _file;",
                        "Assert.AreEqual(_file, Path.GetFullPath(SaveSystem.ResolveDbPath()))",
                        "Assert.IsFalse(File.Exists(_file))"),
    "MigrationTests": ("Path.GetTempPath()", "SaveSystem.DbPath = _file;",
                       "Assert.AreEqual(_file, Path.GetFullPath(SaveSystem.ResolveDbPath()))",
                       "Assert.IsFalse(File.Exists(_file))"),
    "MarketSaveTests": ("Path.GetTempPath()", "SaveSystem.DbPath = file;",
                        "Assert.AreEqual(file, SaveSystem.ResolveDbPath())", "Assert.IsFalse(File.Exists(file))"),
}


def verify_bindings(project):
    for fixture, statements in SAVE_GUARDS.items():
        source = (project / "Assets/Tests/EditMode" / (fixture + ".cs")).read_text(encoding="utf-8-sig")
        if not all(statement in source for statement in statements):
            raise ValueError(f"Check isolated save binding before running {fixture}")


def verify_unity(run, work, output, version):
    editor = Path(os.environ["ProgramFiles"]) / f"Unity {version}/Editor/Unity.exe"
    project = work / "game"
    for folder in ("Assets", "Packages", "ProjectSettings"):
        shutil.copytree(GAME / folder, project / folder)
    verify_bindings(project)
    xml = output / "tests.xml"
    run([editor, "-batchmode", "-nographics", "-projectPath", project, "-runTests",
         "-testPlatform", "EditMode", "-assemblyNames", "Save.Tests", "-testResults", xml,
         "-logFile", output / "editor.log"])
    return verify_report(xml)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("group", choices=("core", "server", "unity", "report", "contract"))
    parser.add_argument("--xml", type=Path)
    args = parser.parse_args()
    if (args.group == "report") != (args.xml is not None):
        parser.error("--xml is required only for report")
    temp = Path(tempfile.gettempdir()).resolve()
    if temp.is_relative_to(ROOT) or temp.is_relative_to(Path.home() / "AppData/LocalLow"):
        parser.error("TEMP must be outside the repository and LocalLow")
    output = Path(tempfile.mkdtemp(prefix="wir-check-", dir=temp))
    print(f"Evidence: {output}", flush=True)
    summary = {"group": args.group, "python": platform.python_version(), "result": "failed",
               "started": datetime.now(timezone.utc).isoformat()}
    try:
        git = ["git", "--no-optional-locks", "-c", "core.quotepath=false"]
        summary["git"] = subprocess.check_output([*git, "--version"], cwd=ROOT, text=True).strip()
        summary["head"] = subprocess.check_output([*git, "rev-parse", "HEAD"], cwd=ROOT, text=True).strip()
        status = subprocess.check_output([*git, "status", "--short", "--branch", "-uall"], cwd=ROOT)
        (output / "status.txt").write_bytes(status)
        version = (GAME / "ProjectSettings/ProjectVersion.txt").read_text().splitlines()[0].split()[-1]
        summary["projectUnity"] = version
        with tempfile.TemporaryDirectory(dir=output) as folder, (output / "run.log").open("w", encoding="utf-8") as log:
            work = Path(folder)
            # 子进程临时库和工作目录均限定在本次运行内。日志、XML 和版本记录独立保留。
            scratch = work / "temp"
            scratch.mkdir()
            env = dict(os.environ, TEMP=str(scratch), TMP=str(scratch), TMPDIR=str(scratch), PYTHONUTF8="1")

            def run(command, stdin=""):
                print(">", subprocess.list2cmdline(command), file=log, flush=True)
                result = subprocess.run(command, cwd=work, env=env, input=stdin, stdout=subprocess.PIPE,
                                        stderr=subprocess.STDOUT, encoding="utf-8", errors="replace",
                                        creationflags=getattr(subprocess, "CREATE_NO_WINDOW", 0))
                print(result.stdout, file=log, flush=True)
                print(result.stdout, flush=True)
                result.check_returncode()
                return result.stdout

            if args.group == "core":
                summary.update(verify_core(run, work))
            elif args.group == "unity":
                summary.update(verify_unity(run, work, output, version))
            elif args.group == "report":
                summary.update(verify_report(args.xml))
                summary["source"] = str(args.xml.resolve())
            elif args.group == "server":
                summary["pwsh"] = run(["pwsh", "--version"]).strip()
                run(["pwsh", "-NoProfile", "-File", ROOT / "ops/scripts/test-local-server.ps1", "-BuildOnly"])
            else:
                run([sys.executable, "-u", CHECKER, "--core"])
        summary["result"] = "passed"
        return 0
    except (OSError, ValueError, ET.ParseError, subprocess.CalledProcessError) as error:
        summary["error"] = str(error)
        return 1
    finally:
        summary["ended"] = datetime.now(timezone.utc).isoformat()
        message = json.dumps(summary, ensure_ascii=False, indent=2)
        (output / "summary.json").write_text(message + "\n", encoding="utf-8")
        print(message)


if __name__ == "__main__":
    sys.exit(main())
