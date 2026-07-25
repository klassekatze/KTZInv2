using Sandbox.ModAPI.Ingame;
using System;
using System.Collections.Generic;
using System.Linq;
using VRage;
using VRage.Game.ModAPI.Ingame;

namespace IngameScript
{ 
	partial class Program : MyGridProgram
	{
		static bool USE_SKITS = false;//whether to use survival kits in autocrafting
		static bool ASSEMBLE = true;//auto assemble items to the quota dictated by Autocraft LCD
		static bool DISASSEMBLE = false;//auto disassemble items in excess of quota
		static int ASSEMBLE_MARGIN = 50;//margin of error around quota before doing any of that
		static bool ASM_FLUSH = false;//whether to periodically clear inputs of an assembler that is not producing
		static bool ASM_SHUFFLE = false;//whether to periodically move the first item to back of queue if not producing

		static string AUTOCRAFT_LCD_KEYWORD = "KTZ Autocraft";


		static int connectEventInterval = 10;
		static UpdateFrequency updateFrequency = UpdateFrequency.Update1 | UpdateFrequency.Update10 | UpdateFrequency.Update100;


		static int MAX_TRANSFERS_PER_OP = 4;
		//moving items is fundamentally expensive, moreso that it seems. this limits the amount of actual stacks moved in a given operation.
		//Lower numbers make performance more consistent and thus reliable with things like pblimiter, but
		//can result in it taking several passes over the grid to get things to their final destinations if things are sufficiently disordered.
		static double MAX_TRANSFER_MS = 0.05;//secondary sancheck

		static bool SORT = true;//whether to do any of that item sorting stuff at all.
								//Note: Even if sorting isn't otherwise used, input flushing of jammed assemblers won't
								//happen without a tagged cargo for Ingots, Components
		static bool MERGE_STACKS = true;
		//whether to merge multiple stacks of the same itemtype in a given container when possible
		//could cause desync, they say? idk. stacks should only be fragmented like this by player action

		static bool ISYCOMPAT = true;

		//these are blocks by DefinitionDisplayNameText
		//containers that cannot or should not be managed, ever, typically due to lack of conveyor support
		static string[] ignoreBlockTypes = {
			"Cargo Crate",
			"Lockers",
			"Armory Lockers",
			"Armory",
			"Weapon Rack",
			"Control Seat",
			"Parachute Hatch",
			"Control Station",
			"Vending Machine"
		};

		/*//this like 
		static string[] defaultLockBlockTypes = {

		};*/





		//PERFORMANCE CONTROLS
		static bool CARGODBG = false;
		static double maxScriptTimeMSPerSec = 0.1;//maximum ms per sec, exceeding causes the script to pause itself to compensate
		static public int blockInterval = 5;//ticks to wait for next block scan when nothing has been moved
		static public int blockIntervalMove = 15;//ticks to wait if the last op required moving items around



		static public Program gProgram = null;
		static public DateTime bootTime;
		public Program()
		{
			gProgram = this;
			resourceLoader = new ResourceLoader();
			resourceLoader.p = this;
			bootTime = DateTime.Now;

			log("BOOT", LT.LOG_N);
			//Config = new Config_();
			Runtime.UpdateFrequency = updateFrequency;// UpdateFrequency.Update1;//| */UpdateFrequency.Update10 | UpdateFrequency.Update100;
		}

		public void Save()
		{
			// Called when the program needs to save its state. Use
			// this method to save your state to the Storage field
			// or some other means. 
			// 
			// This method is optional and can be removed if not
			// needed.
		}
		public static int tick = -1;
		static BurnoutTrack bt60 = new BurnoutTrack(60, maxScriptTimeMSPerSec);

		static Profiler initP = new Profiler("init");
		static Profiler mainP = new Profiler("main");

		int uf1 = 0;
		int uf10 = 0;
		int uf100 = 0;

		double tbtticks = 0;
		DateTime ltickt = DateTime.Now;

		#region premain
		public void Main(string arg, UpdateType upd)
		{
			tick += 1;
			/*DateTime ntick = DateTime.Now;
			if(tick > 1)tbtticks += (ntick- ltickt).TotalMilliseconds;
			ltickt = ntick;
			//else if (updateFrequency == UpdateFrequency.Update10) tick += 10;
			//else if (updateFrequency == UpdateFrequency.Update100) tick += 100;

			if ((upd & UpdateType.Update1) != 0) uf1++;
			if ((upd & UpdateType.Update10) != 0) uf10++;
			if ((upd & UpdateType.Update100) != 0) uf100++;*/


			/*Echo(tick + "");
			Echo(uf1 + "");
			Echo(uf10 + "");
			Echo(uf100 + "");
			Echo((tbtticks/ tick)+"");*/
			//Echo((upd & UpdateType.Update1) != 0 ? "Update1" : "");
			//Echo((upd & UpdateType.Update10) != 0 ? "Update10" : "");
			//Echo((upd & UpdateType.Update100) != 0 ? "Update100" : "");

			#region burnoutfailsafepre
			if (bt60.burnoutpre()) return;
			#endregion

			if (tick % 20 == 0) if (Me.Closed)
				{
					Runtime.UpdateFrequency = UpdateFrequency.None;
					return;
				}
			mainP.start();
			main(arg, upd);
			mainP.stop();
			if (tick % 5 == 0)
			{
				Echo(tick.ToString());
				if (profileLog != null) profileLog.WriteText("name:ms1t:ms60t\n" + Profiler.getAllReports());
				if (gInv != null)
				{
					Echo(gInv.lastStatus);
				}
			}
			if (consoleLog != null && tick % 5 == 0)
			{
				if (Logger.loggedMessagesDirty)
				{
					Logger.updateLoggedMessagesRender();
					consoleLog.WriteText(Logger.loggedMessagesRender);
				}
			}
			#region burnoutfailsafepost
			if (bt60.burnoutpost()) return;
			#endregion
		}

		#endregion

		static Inventory gInv = null;
		static Autocraft gAutocraft = null;
		static AssemblerMgr gAssemblerMgr = null;


		bool first = true;
		void main(string arg, UpdateType upd)
		{
			initP.start();
			if (tick % 10 == 0)
			{
				resourceLoader.update();
			}
			initP.stop();
			if (resourceLoader.neverFullyLoaded)
			{
				Echo("INITIALIZING: " + resourceLoader.step + "/11");
				if (statusLog != null) statusLog.WriteText("INIT: " + resourceLoader.step + "/11");
				return;
			}
			if (first)
			{
				first = false;

				gInv = new Inventory();
				gInv.updateContainers(inventoryBlocks);
				gAssemblerMgr = new AssemblerMgr();
				gAutocraft = new Autocraft();
				log("Basic structures initialized, pausing for 1 second.");
				bt60.setwait(60);
			}
			if (tick % connectEventInterval == 0) connectEvent2();
			if (SLEEPING) return;


			if (autocraftingLCD != null)
			{
				gAssemblerMgr.update();
			}
			gInv.update();
			if (tick % 60 * 5 == 0)
			{
				//if (statusLog != null) statusLog.WriteText(invInterface.listInv());

				if (autocraftingLCD != null)
				{
					aclcd.s();
					var txt = autocraftingLCD.GetText();
					//if(txt.StartsWith(""))
					gAutocraft.readLCD(txt);
					aclcd.e();
					aclcd2.s();
					var o = gAutocraft.writeLCD();
					autocraftingLCD.WriteText(o);
					aclcd2.e();
				}
			}
			if (arg == "clearasm")
			{
				foreach(var asm in assemblers)
				{
					asm.ClearQueue();
				}
			}
			if (arg == "test")
			{
				var asm = assemblers[0];
				var bp = Autocraft.blueprints.First().Value;



				List<MyProductionItem> pro = new List<MyProductionItem>();
				asm.GetQueue(pro);
				if (pro.Count == 0)
				{
					asm.AddQueueItem(bp, (MyFixedPoint)1000);
				}
				else
				{
					var e = pro[0];
					asm.InsertQueueItem(0, bp, (MyFixedPoint)(-500));
				}
			}
			else if (arg == "log")
			{
				Logger.writeSuperlog();
			}
		}
		static Profiler aclcd = new Profiler("aclcd1");
		static Profiler aclcd2 = new Profiler("aclcd2");

		bool SLEEPING = false;

		static string nosort = "No Sorting";
		static string nosort2 = "No IIM";
		class ConnectorInfo
		{
			bool lcon = false;
			public IMyShipConnector connector = null;
			public IMyShipConnector otherConnector = null;

			public bool sortConnected = false;
			//public bool blockConnected = false;

			public bool upd()
			{
				var con = connector.Status == MyShipConnectorStatus.Connected;
				var o = connector.OtherConnector;
				if (lcon != con)
				{
					lcon = con;
					if (!con) o = null;
					otherConnector = o;
					sortConnected = false;
					if (otherConnector != null)
					{
						var n = connector.CustomName;
						var n2 = otherConnector.CustomName;
						if (n.Contains(nosort) || n.Contains(nosort2) ||
						n2.Contains(nosort) || n2.Contains(nosort2))
						{
							sortConnected = false;
						}
						else sortConnected = true;
					}
					return true;
				}
				else return false;
			}

		}
		Dictionary<IMyShipConnector, ConnectorInfo> connectorState = new Dictionary<IMyShipConnector, ConnectorInfo>();

		Dictionary<IMyCubeGrid, IMyShipConnector> getCgridmap = new Dictionary<IMyCubeGrid, IMyShipConnector>();
		List<IMyCubeGrid> getCbl = new List<IMyCubeGrid>();
		int ltick = -1;
		IMyShipConnector getRelevantConnector(IMyTerminalBlock b)
		{
			if (ltick != tick)
			{
				getCgridmap.Clear();
				getCbl.Clear();
				foreach (var c in connectors)
				{
					var o = c.OtherConnector;
					if (o != null) getCgridmap[c.OtherConnector.CubeGrid] = c;
				}
			}
			IMyShipConnector match = null;
			getCgridmap.TryGetValue(b.CubeGrid, out match);
			if (match != null) return match;
			else
			{
				if (!getCbl.Contains(b.CubeGrid))
				{
					foreach (var kvp in connectorState)
					{
						var v = kvp.Value; ;
						if (v.otherConnector != null && v.otherConnector.CubeGrid == b.CubeGrid)
						{
							if (v.sortConnected) return getCgridmap[b.CubeGrid] = v.connector;
							else
							{
								getCbl.Add(b.CubeGrid);
								return null;
							}
						}
					}
					foreach (var kvp in connectorState)
					{
						var v = kvp.Value; ;
						if (v.otherConnector != null && v.sortConnected)
						{
							if (b.IsSameConstructAs(v.otherConnector))
							{
								return getCgridmap[b.CubeGrid] = v.connector;
							}
						}
					}
				}
				else return null;
			}
			getCbl.Add(b.CubeGrid);
			return null;
		}


		public bool updateConnectors()
		{
			bool evnt = false;
			foreach (var c in connectors)
			{
				ConnectorInfo v = null;
				connectorState.TryGetValue(c, out v);
				if (v == null)
				{
					v = new ConnectorInfo();
					v.connector = c;
					connectorState[c] = v;
				}
				evnt = v.upd() || evnt;
			}
			return evnt;
		}
		public void recalcInvBlocks()
		{
			List<IMyTerminalBlock> blox = new List<IMyTerminalBlock>();
			GridTerminalSystem.GetBlocksOfType(blox);
			inventoryBlocks.Clear();
			List<IMyCubeGrid> subGrids = new List<IMyCubeGrid>();
			List<IMyCubeGrid> notSubGrids = new List<IMyCubeGrid>();
			foreach (var b in blox)
			{
				if (b.HasInventory && b.HasPlayerAccess(Me.OwnerId))
				{
					if (b.CubeGrid == Me.CubeGrid) inventoryBlocks.Add(b);
					else
					{
						if (!notSubGrids.Contains(b.CubeGrid))
						{
							if (b.IsSameConstructAs(Me)) subGrids.Add(b.CubeGrid);
							else notSubGrids.Add(b.CubeGrid);
						}
						if (subGrids.Contains(b.CubeGrid)) inventoryBlocks.Add(b);
						else
						{
							var rc = getRelevantConnector(b);
							if (rc != null)
							{
								ConnectorInfo v = null;
								connectorState.TryGetValue(rc, out v);
								if (v != null && v.sortConnected)
								{
									inventoryBlocks.Add(b);
								}
							}
						}
					}
				}
			}
			gInv.updateContainers(inventoryBlocks);
		}

		bool cnctE = false;
		public void connectEvent2()
		{
			try
			{
				bool evnt = updateConnectors();

				if (evnt)
				{

					log("connector change");
					List<IMyProgrammableBlock> pgms = new List<IMyProgrammableBlock>();
					GridTerminalSystem.GetBlocksOfType(pgms, b => b != Me && b.HasPlayerAccess(Me.OwnerId) && b.CustomData.StartsWith("KTZINV") && b.IsWorking);
					bool awake = true;
					if (pgms.Count > 0)
					{
						bool stati = Me.CubeGrid.IsStatic;
						foreach (var c in pgms)
						{
							if (c.CubeGrid.IsStatic && !stati)
							{
								awake = false;
								break;
							}
						}
						if (awake)
						{
							foreach (var c in pgms)
							{
								if (c.EntityId < Me.EntityId && (!stati || c.CubeGrid.IsStatic))
								{
									awake = false;
									break;
								}
							}
						}
					}
					SLEEPING = !awake;
					if (SLEEPING)
					{
						gInv.lastStatus = "Sleeping while a connected KTZInv runs.";
						if (statusLog != null) statusLog.WriteText(gInv.lastStatus);
						return;
					}

					recalcInvBlocks();
				}
			}
			catch (Exception e)//because torch or something i forget
			{
				if (!cnctE)
				{
					cnctE = true;
					log("Exception: " + e.ToString());
				}
			}
		}
	}
}
